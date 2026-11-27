using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using ByteOracle.Desktop.ViewModels;

namespace ByteOracle.Desktop.Views;

public sealed partial class ShellView : UserControl
{
    public ShellView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is ShellViewModel shell)
            {
                shell.Palette.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(CommandPaletteViewModel.IsOpen) && shell.Palette.IsOpen)
                    {
                        Dispatcher.UIThread.Post(() => PaletteInput.Focus(), DispatcherPriority.Loaded);
                    }
                };
            }
        };
    }

    private void OnPaletteBackdropPressed(object? sender, PointerPressedEventArgs e) =>
        (DataContext as ShellViewModel)?.Palette.CloseCommand.Execute(null);

    private void OnPaletteItemActivated(object? sender, TappedEventArgs e) =>
        (DataContext as ShellViewModel)?.Palette.RunCommand.Execute(null);
}
