using Avalonia.Controls;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using ByteOracle.Desktop.Services;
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
                    if (e.PropertyName != nameof(LockViewModel.Step))
                    {
                        return;
                    }

                    RevealStep();
                    if (vm.IsUnlock)
                    {
                        FocusPassword();
                    }
                };
            }
        };
    }

    /// <summary>Each step slides up a few pixels and fades in, so the change of context is visible.</summary>
    private void RevealStep()
    {
        if (MotionPreference.Reduced)
        {
            return;
        }

        var transitions = StepHost.Transitions;
        StepHost.Transitions = null;
        StepHost.Opacity = 0;
        StepHost.RenderTransform = TransformOperations.Parse("translateY(8px)");
        StepHost.Transitions = transitions;
        Dispatcher.UIThread.Post(
            () =>
            {
                StepHost.Opacity = 1;
                StepHost.RenderTransform = TransformOperations.Parse("translateY(0px)");
            },
            DispatcherPriority.Render);
    }

    /// <summary>
    /// The emblem only uses space the headline and start-up log leave free (they occupy ~640px on the left);
    /// on narrow windows it shrinks, and below 220px it is hidden rather than overlapping text.
    /// </summary>
    private void OnHeroSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        var free = e.NewSize.Width - 640 - 48;
        var size = Math.Min(440, Math.Min(free, e.NewSize.Height - 160));
        Emblem.IsVisible = size >= 220;
        Emblem.Width = Emblem.Height = Math.Max(0, size);
    }

    private void FocusPassword() =>
        Dispatcher.UIThread.Post(() => UnlockPassword.Focus(), DispatcherPriority.Loaded);
}
