using Avalonia;
using Avalonia.Media;

namespace ByteOracle.Desktop.Controls;

/// <summary>Status beacon: a solid dot with a ring that expands and fades every 2.4 s.</summary>
public sealed class Beacon : AnimatedControl
{
    public static readonly StyledProperty<IBrush?> FillProperty =
        AvaloniaProperty.Register<Beacon, IBrush?>(nameof(Fill), new SolidColorBrush(Color.Parse("#00E5FF")));

    public IBrush? Fill
    {
        get => GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var max = Math.Min(Bounds.Width, Bounds.Height) / 2;
        var dot = Math.Max(2, max * 0.42);
        if (Fill is ISolidColorBrush solid && !MotionReduced)
        {
            var phase = Time % 2.4 / 2.4;
            var eased = 1 - Math.Pow(1 - phase, 3);
            var alpha = (byte)(150 * (1 - eased));
            context.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(alpha, solid.Color.R, solid.Color.G, solid.Color.B)), 1), center, dot + (max - dot) * eased, dot + (max - dot) * eased);
        }

        context.DrawEllipse(Fill, null, center, dot, dot);
    }
}

/// <summary>Block text cursor that blinks at ~0.9 Hz. Only redraws when its state flips.</summary>
public sealed class Caret : AnimatedControl
{
    private static readonly IBrush Signal = new SolidColorBrush(Color.Parse("#00E5FF"));

    private static bool On(double t) => MotionReduced || t % 1.1 < 0.55;

    protected override bool NeedsRedraw(double previous, double now) => On(previous) != On(now);

    public override void Render(DrawingContext context)
    {
        if (On(Time))
        {
            context.FillRectangle(Signal, new Rect(0, 0, Bounds.Width, Bounds.Height));
        }
    }
}

/// <summary>Horizontal scan line that glides up and down across its bounds (10 s round trip).</summary>
public sealed class ScanBeam : AnimatedControl
{
    private static readonly IBrush Beam = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
        GradientStops =
        {
            new GradientStop(Color.Parse("#0000E5FF"), 0),
            new GradientStop(Color.Parse("#B300E5FF"), 0.5),
            new GradientStop(Color.Parse("#0000E5FF"), 1),
        },
    };

    private static readonly IBrush Trail = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
        GradientStops =
        {
            new GradientStop(Color.Parse("#0000E5FF"), 0),
            new GradientStop(Color.Parse("#1400E5FF"), 0.5),
            new GradientStop(Color.Parse("#0000E5FF"), 1),
        },
    };

    public override void Render(DrawingContext context)
    {
        if (MotionReduced)
        {
            return;
        }

        var travel = Bounds.Height * 0.36;
        var y = Bounds.Height / 2 + Math.Sin(Time * 2 * Math.PI / 10) * travel;
        context.FillRectangle(Trail, new Rect(0, y - 10, Bounds.Width, 20));
        context.FillRectangle(Beam, new Rect(0, y - 1, Bounds.Width, 2));
    }
}
