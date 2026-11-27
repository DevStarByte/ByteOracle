using System.Diagnostics;
using Avalonia.Threading;
using ByteOracle.Desktop.Services;

namespace ByteOracle.Desktop.Controls;

/// <summary>
/// One shared 30 fps clock for all ambient motion (beacons, scan beam, caret, network core).
/// XAML animations tick at the display refresh rate (180 Hz on high-refresh monitors) and repaint
/// the window on every tick; batching ambient motion onto a single slower clock keeps idle CPU low.
/// The timer only runs while something subscribes and motion is not reduced.
/// </summary>
public static class AmbientClock
{
    private static readonly Stopwatch Watch = Stopwatch.StartNew();
    private static readonly List<Action<double>> Subscribers = [];
    private static DispatcherTimer? _timer;

    static AmbientClock()
    {
        MotionPreference.Changed += (_, _) => UpdateTimer();
    }

    public static double Now => Watch.Elapsed.TotalSeconds;

    public static void Subscribe(Action<double> onTick)
    {
        Subscribers.Add(onTick);
        UpdateTimer();
    }

    public static void Unsubscribe(Action<double> onTick)
    {
        Subscribers.Remove(onTick);
        UpdateTimer();
    }

    private static void UpdateTimer()
    {
        var shouldRun = Subscribers.Count > 0 && !MotionPreference.Reduced;
        if (shouldRun && _timer is null)
        {
            _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(1000.0 / 30) };
            _timer.Tick += (_, _) =>
            {
                var now = Now;
                foreach (var subscriber in Subscribers.ToArray())
                {
                    subscriber(now);
                }
            };
            _timer.Start();
        }
        else if (!shouldRun && _timer is not null)
        {
            _timer.Stop();
            _timer = null;
        }
    }
}
