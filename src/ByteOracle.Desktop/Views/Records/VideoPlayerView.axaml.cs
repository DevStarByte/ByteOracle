using Avalonia.Controls;
using Avalonia.Input;
using ByteOracle.Desktop.Localization;
using ByteOracle.Desktop.Services;

namespace ByteOracle.Desktop.Views.Records;

public sealed partial class VideoPlayerView : UserControl
{
    public VideoPlayerView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => UpdateTips();
    }

    protected override void OnAttachedToVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Loc.Instance.CultureChanged += OnCultureChanged;
        UpdateTips();
    }

    protected override void OnDetachedFromVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Loc.Instance.CultureChanged -= OnCultureChanged;
        if (DataContext is VideoPlayback playback)
        {
            playback.PropertyChanged -= OnPlaybackChanged;
        }
    }

    private void OnCultureChanged(object? sender, EventArgs e) => UpdateTips();

    private void UpdateTips()
    {
        if (DataContext is not VideoPlayback playback)
        {
            return;
        }

        playback.PropertyChanged -= OnPlaybackChanged;
        playback.PropertyChanged += OnPlaybackChanged;
        ToolTip.SetTip(PlayButton, Loc.Get(playback.IsPlaying ? "Media.Pause" : "Media.Play"));
        ToolTip.SetTip(MuteButton, Loc.Get(playback.IsMuted ? "Media.Unmute" : "Media.Mute"));
    }

    private void OnPlaybackChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(VideoPlayback.IsPlaying) or nameof(VideoPlayback.IsMuted))
        {
            UpdateTips();
        }
    }

    private void OnSurfacePressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is VideoPlayback playback && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            playback.TogglePlayCommand.Execute(null);
            e.Handled = true;
        }
    }
}
