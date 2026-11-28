using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using ByteOracle.Desktop.Services;
using ByteOracle.Desktop.ViewModels;

namespace ByteOracle.Desktop.Views;

public sealed partial class MainWindow : Window
{
    private readonly AppSettings _settings;
    private readonly AutoLockService _autoLock;
    private readonly EditSessions? _sessions;
    private bool _flushedForClose;

    // Parameterless constructor for the XAML previewer only.
    public MainWindow()
        : this(null!, null!, null)
    {
    }

    public MainWindow(AppSettings settings, AutoLockService autoLock, EditSessions? sessions)
    {
        _settings = settings;
        _autoLock = autoLock;
        _sessions = sessions;
        InitializeComponent();

        if (settings?.Data is { WindowWidth: > 0, WindowHeight: > 0 } data)
        {
            Width = data.WindowWidth!.Value;
            Height = data.WindowHeight!.Value;
            if (data.WindowMaximized)
            {
                WindowState = WindowState.Maximized;
            }
        }

        // Any input counts as activity for auto-lock, including events handled by controls.
        AddHandler(KeyDownEvent, (_, _) => _autoLock?.RegisterActivity(), RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerMovedEvent, (_, _) => _autoLock?.RegisterActivity(), RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerPressedEvent, (_, _) => _autoLock?.RegisterActivity(), RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyDownEvent, OnGlobalKeyDown, RoutingStrategies.Tunnel);

        // Continuous XAML animations are scoped under ".motion"; removing the class stops them all.
        ApplyMotion();
        MotionPreference.Changed += (_, _) => ApplyMotion();
    }

    private void ApplyMotion() => Root.Classes.Set("motion", !MotionPreference.Reduced);

    /// <summary>Closing the window always locks the vault (after the autosaves above were written).</summary>
    protected override void OnClosed(EventArgs e)
    {
        (DataContext as MainWindowViewModel)?.LockForExit();
        base.OnClosed(e);
    }

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        // Write pending autosaves once, then close for real.
        if (_sessions is not null && !_flushedForClose)
        {
            e.Cancel = true;
            _flushedForClose = true;
            try
            {
                await _sessions.FlushAllAsync();
            }
            finally
            {
                Close();
            }

            return;
        }

        if (_settings is not null)
        {
            _settings.Data.WindowMaximized = WindowState == WindowState.Maximized;
            if (WindowState == WindowState.Normal)
            {
                _settings.Data.WindowWidth = Width;
                _settings.Data.WindowHeight = Height;
            }

            _settings.Save();
        }

        base.OnClosing(e);
    }

    private void OnGlobalKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainWindowViewModel { Content: ShellViewModel shell })
        {
            return;
        }

        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        if (ctrl && e.Key == Key.K)
        {
            shell.Palette.Open();
            e.Handled = true;
        }
        else if (ctrl && e.Key == Key.L)
        {
            shell.LockCommand.Execute(null);
            e.Handled = true;
        }
        else if (shell.MediaViewer.Current is { } viewer && shell.Dialogs.Current is null)
        {
            switch (e.Key)
            {
                case Key.Escape:
                    viewer.CloseCommand.Execute(null);
                    break;
                case Key.Left:
                    viewer.PreviousCommand.Execute(null);
                    break;
                case Key.Right:
                    viewer.NextCommand.Execute(null);
                    break;
                case Key.Space:
                    viewer.TogglePlay();
                    break;
                case Key.M:
                    viewer.ToggleMute();
                    break;
                default:
                    return;
            }

            e.Handled = true;
        }
        else if (shell.Palette.IsOpen)
        {
            switch (e.Key)
            {
                case Key.Escape:
                    shell.Palette.CloseCommand.Execute(null);
                    e.Handled = true;
                    break;
                case Key.Down:
                    shell.Palette.MoveSelection(1);
                    e.Handled = true;
                    break;
                case Key.Up:
                    shell.Palette.MoveSelection(-1);
                    e.Handled = true;
                    break;
                case Key.Enter:
                    shell.Palette.RunCommand.Execute(null);
                    e.Handled = true;
                    break;
            }
        }
    }
}
