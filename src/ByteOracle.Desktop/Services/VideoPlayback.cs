using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LibVLCSharp.Shared;

namespace ByteOracle.Desktop.Services;

/// <summary>
/// One video being played. VLC decodes on its own threads into a native buffer; each finished frame is
/// copied into <see cref="Frame"/> on the UI thread. State properties are only changed on the UI thread.
/// </summary>
public sealed partial class VideoPlayback : ObservableObject, IDisposable
{
    private readonly Stream _content;
    private readonly StreamMediaInput _input;
    private readonly Media _media;
    private readonly MediaPlayer _player;
    private readonly Action<VideoPlayback> _release;
    private readonly object _frameGate = new();

    // Native callbacks must stay referenced for as long as VLC may call them.
    private readonly MediaPlayer.LibVLCVideoFormatCb _formatCb;
    private readonly MediaPlayer.LibVLCVideoCleanupCb _cleanupCb;
    private readonly MediaPlayer.LibVLCVideoLockCb _lockCb;
    private readonly MediaPlayer.LibVLCVideoUnlockCb _unlockCb;
    private readonly MediaPlayer.LibVLCVideoDisplayCb _displayCb;

    private IntPtr _buffer;
    private int _width;
    private int _height;
    private int _pitch;
    private int _framePosted;
    private int _disposed;
    private bool _syncingPosition;
    private long _lengthMs;
    private volatile bool _formatSeen;

    [ObservableProperty]
    private WriteableBitmap? _frame;

    [ObservableProperty]
    private bool _isPlaying;

    [ObservableProperty]
    private bool _isEnded;

    [ObservableProperty]
    private bool _hasError;

    [ObservableProperty]
    private bool _hasStarted;

    /// <summary>Time runs but VLC never produced a picture: the codec is missing (e.g. H.264 without VLC's ffmpeg plugin).</summary>
    [ObservableProperty]
    private bool _noPicture;

    /// <summary>Playback position from 0 to 1; setting it seeks.</summary>
    [ObservableProperty]
    private double _position;

    [ObservableProperty]
    private string _timeLabel = "0:00 / 0:00";

    [ObservableProperty]
    private int _volume = 80;

    [ObservableProperty]
    private bool _isMuted;

    internal VideoPlayback(LibVLC libVlc, Stream content, Action<VideoPlayback> release, bool muted = false)
    {
        _content = content;
        _release = release;
        _input = new StreamMediaInput(content);
        _media = muted ? new Media(libVlc, _input, ":no-video-title-show", ":no-audio") : new Media(libVlc, _input, ":no-video-title-show");
        _player = new MediaPlayer(_media) { EnableHardwareDecoding = false };

        _formatCb = OnFormat;
        _cleanupCb = OnCleanup;
        _lockCb = OnLock;
        _unlockCb = OnUnlock;
        _displayCb = OnDisplay;
        _player.SetVideoFormatCallbacks(_formatCb, _cleanupCb);
        _player.SetVideoCallbacks(_lockCb, _unlockCb, _displayCb);

        _player.Playing += (_, _) => OnUi(() =>
        {
            IsPlaying = true;
            IsEnded = false;
            HasStarted = true;
            _player.Volume = IsMuted ? 0 : Volume;
        });
        _player.Paused += (_, _) => OnUi(() => IsPlaying = false);
        _player.Stopped += (_, _) => OnUi(() => IsPlaying = false);
        _player.EndReached += (_, _) => OnUi(() =>
        {
            IsPlaying = false;
            IsEnded = true;
            NoPicture = !_formatSeen;
            SyncPosition(1, _lengthMs);
        });
        _player.EncounteredError += (_, _) => OnUi(() =>
        {
            IsPlaying = false;
            HasError = true;
        });
        _player.LengthChanged += (_, e) => OnUi(() =>
        {
            _lengthMs = e.Length;
            UpdateTimeLabel(_player.Time);
        });
        _player.TimeChanged += (_, e) => OnUi(() =>
        {
            SyncPosition(_lengthMs > 0 ? (double)e.Time / _lengthMs : 0, e.Time);
            if (!_formatSeen && e.Time > 1500)
            {
                NoPicture = true;
            }
        });
    }

    /// <summary>Raised on the UI thread after <see cref="Frame"/> received new pixels.</summary>
    public event EventHandler? FrameReady;

    public bool IsDisposed => Volatile.Read(ref _disposed) == 1;

    public void Play()
    {
        if (IsDisposed)
        {
            return;
        }

        if (IsEnded)
        {
            _player.Stop();
            IsEnded = false;
        }

        _player.Play();
    }

    public void Pause()
    {
        if (!IsDisposed && _player.CanPause)
        {
            _player.SetPause(true);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        // Stop blocks until VLC's threads are done with the stream and the frame buffer.
        _player.Stop();
        _player.Dispose();
        _media.Dispose();
        _input.Dispose();
        _content.Dispose();
        lock (_frameGate)
        {
            FreeBuffer();
        }

        _release(this);
        if (Dispatcher.UIThread.CheckAccess())
        {
            ClearUi();
        }
        else
        {
            Dispatcher.UIThread.Post(ClearUi);
        }
    }

    [RelayCommand]
    private void TogglePlay()
    {
        if (IsPlaying)
        {
            Pause();
        }
        else
        {
            Play();
        }
    }

    [RelayCommand]
    private void ToggleMute() => IsMuted = !IsMuted;

    partial void OnPositionChanged(double value)
    {
        if (_syncingPosition || IsDisposed || !_player.IsSeekable)
        {
            return;
        }

        _player.Position = (float)Math.Clamp(value, 0, 1);
        if (IsEnded && value < 1)
        {
            IsEnded = false;
        }

        UpdateTimeLabel((long)(value * _lengthMs));
    }

    partial void OnVolumeChanged(int value)
    {
        if (!IsDisposed)
        {
            _player.Volume = IsMuted ? 0 : Math.Clamp(value, 0, 100);
        }
    }

    partial void OnIsMutedChanged(bool value)
    {
        if (!IsDisposed)
        {
            _player.Volume = value ? 0 : Volume;
        }
    }

    private static string Format(long ms)
    {
        var t = TimeSpan.FromMilliseconds(Math.Max(0, ms));
        return t.TotalHours >= 1
            ? t.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)
            : t.ToString(@"m\:ss", CultureInfo.InvariantCulture);
    }

    private void SyncPosition(double fraction, long timeMs)
    {
        _syncingPosition = true;
        Position = Math.Clamp(fraction, 0, 1);
        _syncingPosition = false;
        UpdateTimeLabel(timeMs);
    }

    private void UpdateTimeLabel(long timeMs) => TimeLabel = $"{Format(timeMs)} / {Format(_lengthMs)}";

    private void OnUi(Action action) => Dispatcher.UIThread.Post(() =>
    {
        if (!IsDisposed)
        {
            action();
        }
    });

    private void ClearUi()
    {
        IsPlaying = false;
        var frame = Frame;
        Frame = null;
        frame?.Dispose();
    }

    // ----- VLC threads -----
    private uint OnFormat(ref IntPtr opaque, IntPtr chroma, ref uint width, ref uint height, ref uint pitches, ref uint lines)
    {
        // RV32 is BGRX in memory on little-endian machines.
        _formatSeen = true;
        Marshal.Copy("RV32"u8.ToArray(), 0, chroma, 4);
        // Native size: scaling here would need VLC's swscale (ffmpeg plugin), which is not always installed.
        var w = (int)width;
        var h = (int)height;
        pitches = (uint)(w * 4);
        lines = (uint)h;
        lock (_frameGate)
        {
            FreeBuffer();
            _width = w;
            _height = h;
            _pitch = w * 4;
            _buffer = Marshal.AllocHGlobal(_pitch * _height);
        }

        return 1;
    }

    private void OnCleanup(ref IntPtr opaque)
    {
        lock (_frameGate)
        {
            FreeBuffer();
        }
    }

    private IntPtr OnLock(IntPtr opaque, IntPtr planes)
    {
        Monitor.Enter(_frameGate);
        Marshal.WriteIntPtr(planes, _buffer);
        return IntPtr.Zero;
    }

    private void OnUnlock(IntPtr opaque, IntPtr picture, IntPtr planes) => Monitor.Exit(_frameGate);

    private void OnDisplay(IntPtr opaque, IntPtr picture)
    {
        // Coalesce: if the UI has not taken the previous frame yet, it will take the newest one.
        if (Interlocked.Exchange(ref _framePosted, 1) == 0)
        {
            Dispatcher.UIThread.Post(PresentFrame, DispatcherPriority.Render);
        }
    }

    // ----- UI thread -----
    private unsafe void PresentFrame()
    {
        Volatile.Write(ref _framePosted, 0);
        if (IsDisposed)
        {
            return;
        }

        // Decoders may hand over frames padded to a multiple of 16 lines; show only the visible picture.
        // Queried outside the frame lock: VLC's own threads take that lock while decoding.
        uint visibleWidth = 0, visibleHeight = 0;
        _player.Size(0, ref visibleWidth, ref visibleHeight);

        lock (_frameGate)
        {
            if (_buffer == IntPtr.Zero)
            {
                return;
            }

            var width = visibleWidth is > 0 && visibleWidth <= _width ? (int)visibleWidth : _width;
            var height = visibleHeight is > 0 && visibleHeight <= _height ? (int)visibleHeight : _height;
            var frame = Frame;
            var replace = frame is null || frame.PixelSize.Width != width || frame.PixelSize.Height != height;
            if (replace)
            {
                frame = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
            }

            using (var target = frame!.Lock())
            {
                var rowBytes = Math.Min(width * 4, target.RowBytes);
                for (var y = 0; y < height; y++)
                {
                    Buffer.MemoryCopy((void*)(_buffer + (y * _pitch)), (void*)(target.Address + (y * target.RowBytes)), target.RowBytes, rowBytes);
                }
            }

            if (replace)
            {
                var old = Frame;
                Frame = frame;
                old?.Dispose();
            }
        }

        FrameReady?.Invoke(this, EventArgs.Empty);
    }

    private unsafe void FreeBuffer()
    {
        if (_buffer != IntPtr.Zero)
        {
            // Wipe decoded pixels before releasing the memory.
            new Span<byte>((void*)_buffer, _pitch * _height).Clear();
            Marshal.FreeHGlobal(_buffer);
            _buffer = IntPtr.Zero;
        }
    }
}
