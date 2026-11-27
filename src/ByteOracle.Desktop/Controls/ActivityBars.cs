using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace ByteOracle.Desktop.Controls;

/// <summary>One day in the activity series.</summary>
public sealed record ActivityBar(DateOnly Day, int Count);

/// <summary>
/// Single-series bar chart of logged vault events per day. Thin bars with a 2px surface gap,
/// data-ends rounded and anchored to the baseline, recessive gridlines, labels in text ink,
/// and a per-bar hover readout. The panel title names the series, so no legend is drawn.
/// </summary>
public sealed class ActivityBars : Control
{
    public static readonly StyledProperty<IReadOnlyList<ActivityBar>?> ValuesProperty =
        AvaloniaProperty.Register<ActivityBars, IReadOnlyList<ActivityBar>?>(nameof(Values));

    public static readonly StyledProperty<string?> UnitLabelProperty =
        AvaloniaProperty.Register<ActivityBars, string?>(nameof(UnitLabel), "events");

    public static readonly StyledProperty<string?> UnitLabelSingularProperty =
        AvaloniaProperty.Register<ActivityBars, string?>(nameof(UnitLabelSingular), "event");

    private static readonly IBrush Bar = new SolidColorBrush(Color.Parse("#00E5FF"), 0.72);
    private static readonly IBrush BarHover = new SolidColorBrush(Color.Parse("#00E5FF"));
    private static readonly IBrush Stub = new SolidColorBrush(Color.Parse("#26364A"));
    private static readonly IBrush Muted = new SolidColorBrush(Color.Parse("#56657A"));
    private static readonly IBrush Frost = new SolidColorBrush(Color.Parse("#E6EEF5"));
    private static readonly Pen Grid = new(new SolidColorBrush(Color.Parse("#1B2633")), 1, new DashStyle([2, 4], 0));
    private static readonly Pen Baseline = new(new SolidColorBrush(Color.Parse("#2A3B4F")), 1);
    private static readonly Typeface Mono = new(new FontFamily("avares://ByteOracle/Assets/Fonts#JetBrains Mono"));

    private int? _hover;

    static ActivityBars()
    {
        AffectsRender<ActivityBars>(ValuesProperty, UnitLabelProperty, UnitLabelSingularProperty);
    }

    public IReadOnlyList<ActivityBar>? Values
    {
        get => GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    public string? UnitLabel
    {
        get => GetValue(UnitLabelProperty);
        set => SetValue(UnitLabelProperty, value);
    }

    public string? UnitLabelSingular
    {
        get => GetValue(UnitLabelSingularProperty);
        set => SetValue(UnitLabelSingularProperty, value);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var values = Values;
        if (values is null || values.Count == 0)
        {
            return;
        }

        var plot = PlotRect();
        var x = e.GetPosition(this).X;
        int? index = x < plot.Left || x > plot.Right ? null : Math.Clamp((int)((x - plot.Left) / (plot.Width / values.Count)), 0, values.Count - 1);
        if (index != _hover)
        {
            _hover = index;
            InvalidateVisual();
        }
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hover = null;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        var values = Values;
        if (values is null || values.Count == 0)
        {
            return;
        }

        var plot = PlotRect();
        var max = Math.Max(1, values.Max(v => v.Count));
        var niceMax = NiceCeiling(max);

        // Two recessive gridlines with their values.
        foreach (var fraction in new[] { 0.5, 1.0 })
        {
            var y = plot.Bottom - plot.Height * fraction;
            context.DrawLine(Grid, new Point(plot.Left, y), new Point(plot.Right, y));
            var label = Text((niceMax * fraction).ToString("0", CultureInfo.CurrentCulture), Muted);
            context.DrawText(label, new Point(plot.Left - label.Width - 8, y - label.Height / 2));
        }

        var slot = plot.Width / values.Count;
        const double gap = 2;
        var barWidth = Math.Clamp(slot - gap, 2, 22);
        for (var i = 0; i < values.Count; i++)
        {
            var x = plot.Left + i * slot + (slot - barWidth) / 2;
            var value = values[i].Count;
            if (value == 0)
            {
                context.FillRectangle(Stub, new Rect(x, plot.Bottom - 2, barWidth, 2));
                continue;
            }

            var height = Math.Max(3, plot.Height * value / niceMax);
            var rect = new Rect(x, plot.Bottom - height, barWidth, height);
            context.DrawGeometry(i == _hover ? BarHover : Bar, null, TopRounded(rect, 2));
        }

        context.DrawLine(Baseline, new Point(plot.Left, plot.Bottom + 0.5), new Point(plot.Right, plot.Bottom + 0.5));

        // Date labels: first, middle, last.
        foreach (var i in new[] { 0, values.Count / 2, values.Count - 1 }.Distinct())
        {
            var label = Text(values[i].Day.ToString("dd MMM", CultureInfo.CurrentCulture), Muted);
            var cx = plot.Left + i * slot + slot / 2;
            var lx = Math.Clamp(cx - label.Width / 2, plot.Left, plot.Right - label.Width);
            context.DrawText(label, new Point(lx, plot.Bottom + 6));
        }

        if (_hover is { } h)
        {
            var v = values[h];
            var readout = Text($"{v.Day.ToString("ddd dd MMM", CultureInfo.CurrentCulture)}  {v.Count} {(v.Count == 1 ? UnitLabelSingular : UnitLabel)}", Frost);
            var cx = plot.Left + h * slot + slot / 2;
            var box = new Rect(Math.Clamp(cx - readout.Width / 2 - 8, 0, Bounds.Width - readout.Width - 16), 0, readout.Width + 16, readout.Height + 8);
            context.FillRectangle(new SolidColorBrush(Color.Parse("#16202B")), box);
            context.DrawRectangle(new Pen(new SolidColorBrush(Color.Parse("#2A3B4F")), 1), box);
            context.DrawText(readout, new Point(box.X + 8, box.Y + 4));
        }
    }

    private Rect PlotRect() => new(30, 28, Math.Max(10, Bounds.Width - 34), Math.Max(10, Bounds.Height - 50));

    private static FormattedText Text(string s, IBrush brush) =>
        new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Mono, 10, brush);

    private static double NiceCeiling(int max) => max switch
    {
        <= 4 => 4,
        <= 10 => 10,
        _ => Math.Ceiling(max / 10.0) * 10,
    };

    private static StreamGeometry TopRounded(Rect r, double radius)
    {
        radius = Math.Min(radius, Math.Min(r.Width / 2, r.Height));
        var g = new StreamGeometry();
        using var c = g.Open();
        c.BeginFigure(new Point(r.Left, r.Bottom), true);
        c.LineTo(new Point(r.Left, r.Top + radius));
        c.ArcTo(new Point(r.Left + radius, r.Top), new Size(radius, radius), 0, false, SweepDirection.Clockwise);
        c.LineTo(new Point(r.Right - radius, r.Top));
        c.ArcTo(new Point(r.Right, r.Top + radius), new Size(radius, radius), 0, false, SweepDirection.Clockwise);
        c.LineTo(new Point(r.Right, r.Bottom));
        c.EndFigure(true);
        return g;
    }
}
