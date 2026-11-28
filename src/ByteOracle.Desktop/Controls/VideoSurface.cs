using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using ByteOracle.Desktop.Services;

namespace ByteOracle.Desktop.Controls;

/// <summary>Draws the current frame of a <see cref="VideoPlayback"/>, letterboxed to fit.</summary>
public sealed class VideoSurface : Control
{
    public static readonly StyledProperty<VideoPlayback?> PlaybackProperty =
        AvaloniaProperty.Register<VideoSurface, VideoPlayback?>(nameof(Playback));

    static VideoSurface() => AffectsRender<VideoSurface>(PlaybackProperty);

    public VideoPlayback? Playback { get => GetValue(PlaybackProperty); set => SetValue(PlaybackProperty, value); }

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        context.FillRectangle(Brushes.Black, bounds);
        if (Playback?.Frame is not { } frame)
        {
            return;
        }

        var size = frame.Size;
        var scale = Math.Min(bounds.Width / size.Width, bounds.Height / size.Height);
        var w = size.Width * scale;
        var h = size.Height * scale;
        var target = new Rect((bounds.Width - w) / 2, (bounds.Height - h) / 2, w, h);
        context.DrawImage(frame, new Rect(size), target);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PlaybackProperty)
        {
            if (change.OldValue is VideoPlayback old)
            {
                old.FrameReady -= OnFrameReady;
            }

            if (change.NewValue is VideoPlayback current && VisualRoot is not null)
            {
                current.FrameReady += OnFrameReady;
            }
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (Playback is { } playback)
        {
            playback.FrameReady += OnFrameReady;
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (Playback is { } playback)
        {
            playback.FrameReady -= OnFrameReady;
        }
    }

    private void OnFrameReady(object? sender, EventArgs e) => InvalidateVisual();
}
