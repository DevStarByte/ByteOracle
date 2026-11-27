using Avalonia;
using Avalonia.Controls;
using ByteOracle.Desktop.Services;

namespace ByteOracle.Desktop.Controls;

/// <summary>
/// Base for custom-drawn controls with continuous motion, driven by <see cref="AmbientClock"/>.
/// Redraws only while attached and visible; with reduced motion, <see cref="Time"/> stays frozen.
/// </summary>
public abstract class AnimatedControl : Control
{
    private bool _subscribed;

    /// <summary>Seconds on the shared ambient clock.</summary>
    protected double Time { get; private set; }

    protected static bool MotionReduced => MotionPreference.Reduced;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Time = AmbientClock.Now;
        AmbientClock.Subscribe(OnTick);
        MotionPreference.Changed += OnMotionChanged;
        _subscribed = true;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_subscribed)
        {
            AmbientClock.Unsubscribe(OnTick);
            MotionPreference.Changed -= OnMotionChanged;
            _subscribed = false;
        }

        base.OnDetachedFromVisualTree(e);
    }

    /// <summary>Return false to skip a redraw when nothing visible changed between two ticks.</summary>
    protected virtual bool NeedsRedraw(double previous, double now) => true;

    private void OnTick(double now)
    {
        var previous = Time;
        Time = now;
        if (IsEffectivelyVisible && NeedsRedraw(previous, now))
        {
            InvalidateVisual();
        }
    }

    private void OnMotionChanged(object? sender, EventArgs e) => InvalidateVisual();
}
