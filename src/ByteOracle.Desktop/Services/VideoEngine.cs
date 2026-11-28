using ByteOracle.Application.Vault;
using LibVLCSharp.Shared;
using Microsoft.Extensions.Logging;
using LogLevel = Microsoft.Extensions.Logging.LogLevel;

namespace ByteOracle.Desktop.Services;

/// <summary>
/// Owns the shared VLC instance (created on first use) and every active playback.
/// VLC reads from a decrypting stream and renders into memory; nothing is written to disk.
/// All playback stops when the vault locks.
/// </summary>
public sealed partial class VideoEngine : IDisposable
{
    /// <summary>Default options: no on-screen title, no extra windows, no network or media library lookups.</summary>
    private static readonly string[] DefaultOptions =
    [
        "--quiet", "--no-video-title-show", "--no-osd", "--no-snapshot-preview", "--no-stats",
        "--no-metadata-network-access", "--no-lua", "--ignore-config", "--no-media-library",
    ];

    private readonly IVaultService _vault;
    private readonly ILogger<VideoEngine> _logger;
    private readonly string[] _extraOptions;
    private readonly List<VideoPlayback> _active = [];
    private readonly Lock _gate = new();
    private LibVLC? _libVlc;
    private bool _failed;

    public VideoEngine(IVaultService vault, ILogger<VideoEngine> logger)
        : this(vault, logger, [])
    {
    }

    internal VideoEngine(IVaultService vault, ILogger<VideoEngine> logger, string[] extraOptions)
    {
        _vault = vault;
        _logger = logger;
        _extraOptions = extraOptions;
        _vault.StateChanged += OnVaultStateChanged;
    }

    /// <summary>False when VLC's native library could not be loaded (e.g. VLC is not installed on Linux).</summary>
    public bool IsAvailable => Instance() is not null;

    /// <summary>Number of playbacks that have not been disposed.</summary>
    public int ActiveCount
    {
        get
        {
            lock (_gate)
            {
                return _active.Count;
            }
        }
    }

    /// <summary>
    /// Prepares a playback for <paramref name="content"/> (takes ownership of the stream) or returns null
    /// when VLC is unavailable. Playback starts paused until <see cref="VideoPlayback.Play"/> is called.
    /// </summary>
    public VideoPlayback? Create(Stream content) => Create(content, muted: false);

    /// <summary>
    /// Decodes a few frames of a video (silently, in memory) and returns a still scaled to <paramref name="width"/>
    /// pixels, or null when VLC is unavailable or no picture arrives in time. Call on the UI thread.
    /// </summary>
    public async Task<Avalonia.Media.Imaging.Bitmap?> CaptureThumbnailAsync(Stream content, int width, TimeSpan timeout)
    {
        using var playback = Create(content, muted: true);
        if (playback is null)
        {
            return null;
        }

        // The very first frame is often black (fade-in); a few frames in is more representative.
        var ready = new TaskCompletionSource();
        var frames = 0;
        playback.FrameReady += (_, _) =>
        {
            if (++frames >= 4)
            {
                ready.TrySetResult();
            }
        };
        playback.Play();
        try
        {
            await ready.Task.WaitAsync(timeout);
        }
        catch (TimeoutException)
        {
            // Use whatever frame arrived (if any).
        }

        if (playback.Frame is not { } frame)
        {
            return null;
        }

        var height = Math.Max(1, (int)Math.Round(frame.Size.Height * width / frame.Size.Width));
        var still = new Avalonia.Media.Imaging.RenderTargetBitmap(new Avalonia.PixelSize(width, height));
        using (var context = still.CreateDrawingContext())
        {
            context.DrawImage(frame, new Avalonia.Rect(frame.Size), new Avalonia.Rect(0, 0, width, height));
        }

        return still;
    }

    private VideoPlayback? Create(Stream content, bool muted)
    {
        if (Instance() is not { } libVlc)
        {
            content.Dispose();
            return null;
        }

        var playback = new VideoPlayback(libVlc, content, Release, muted);
        lock (_gate)
        {
            _active.Add(playback);
        }

        return playback;
    }

    /// <summary>Stops and disposes every playback (vault lock, shutdown).</summary>
    public void StopAll()
    {
        List<VideoPlayback> active;
        lock (_gate)
        {
            active = [.. _active];
        }

        foreach (var playback in active)
        {
            playback.Dispose();
        }
    }

    public void Dispose()
    {
        _vault.StateChanged -= OnVaultStateChanged;
        StopAll();
        _libVlc?.Dispose();
        _libVlc = null;
    }

    private LibVLC? Instance()
    {
        if (_libVlc is not null || _failed)
        {
            return _libVlc;
        }

        try
        {
            Core.Initialize();
            _libVlc = new LibVLC([.. DefaultOptions, .. _extraOptions]);
        }
        catch (Exception ex) when (ex is VLCException or DllNotFoundException or TypeInitializationException or BadImageFormatException or EntryPointNotFoundException)
        {
            _failed = true;
            LogUnavailable(_logger, ex);
        }

        return _libVlc;
    }

    private void Release(VideoPlayback playback)
    {
        lock (_gate)
        {
            _active.Remove(playback);
        }
    }

    private void OnVaultStateChanged(object? sender, VaultState state)
    {
        if (state == VaultState.Locked)
        {
            StopAll();
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Video playback is unavailable: VLC could not be loaded")]
    private static partial void LogUnavailable(ILogger logger, Exception exception);
}
