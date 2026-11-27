using Avalonia.Controls;
using Avalonia.Threading;
using ByteOracle.Desktop.ViewModels;

namespace ByteOracle.Desktop.Views;

public sealed partial class LockView : UserControl
{
    public LockView()
    {
        InitializeComponent();
        AttachedToVisualTree += (_, _) => FocusPassword();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is LockViewModel vm)
            {
                vm.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(LockViewModel.Step) && vm.IsUnlock)
                    {
                        FocusPassword();
                    }
                };
            }
        };
    }

    private void FocusPassword() =>
        Dispatcher.UIThread.Post(() => UnlockPassword.Focus(), DispatcherPriority.Loaded);
}
