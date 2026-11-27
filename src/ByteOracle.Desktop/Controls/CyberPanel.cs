using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace ByteOracle.Desktop.Controls;

/// <summary>
/// Panel with chamfered (cut) top-left and bottom-right corners, a hairline frame and
/// "targeting reticle" brackets on the two square corners. Used for every surface in the cyber theme.
/// </summary>
public sealed class CyberPanel : Decorator
{
    public static readonly StyledProperty<IBrush?> BackgroundProperty =
        AvaloniaProperty.Register<CyberPanel, IBrush?>(nameof(Background));

    public static readonly StyledProperty<IBrush?> BorderBrushProperty =
        AvaloniaProperty.Register<CyberPanel, IBrush?>(nameof(BorderBrush));

    public static readonly StyledProperty<IBrush?> AccentBrushProperty =
        AvaloniaProperty.Register<CyberPanel, IBrush?>(nameof(AccentBrush));

    public static readonly StyledProperty<double> CutProperty =
        AvaloniaProperty.Register<CyberPanel, double>(nameof(Cut), 10);

    public static readonly StyledProperty<double> BracketLengthProperty =
        AvaloniaProperty.Register<CyberPanel, double>(nameof(BracketLength), 10);

    public static readonly StyledProperty<bool> ShowBracketsProperty =
        AvaloniaProperty.Register<CyberPanel, bool>(nameof(ShowBrackets), true);

    static CyberPanel()
    {
        AffectsRender<CyberPanel>(BackgroundProperty, BorderBrushProperty, AccentBrushProperty, CutProperty, BracketLengthProperty, ShowBracketsProperty);
    }

    public IBrush? Background
    {
        get => GetValue(BackgroundProperty);
        set => SetValue(BackgroundProperty, value);
    }

    public IBrush? BorderBrush
    {
        get => GetValue(BorderBrushProperty);
        set => SetValue(BorderBrushProperty, value);
    }

    public IBrush? AccentBrush
    {
        get => GetValue(AccentBrushProperty);
        set => SetValue(AccentBrushProperty, value);
    }

    public double Cut
    {
        get => GetValue(CutProperty);
        set => SetValue(CutProperty, value);
    }

    public double BracketLength
    {
        get => GetValue(BracketLengthProperty);
        set => SetValue(BracketLengthProperty, value);
    }

    public bool ShowBrackets
    {
        get => GetValue(ShowBracketsProperty);
        set => SetValue(ShowBracketsProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 0 || h <= 0)
        {
            return;
        }

        var c = Math.Min(Cut, Math.Min(w, h) / 3);

        // Half-pixel inset keeps 1px strokes crisp.
        const double o = 0.5;
        var outline = new StreamGeometry();
        using (var g = outline.Open())
        {
            g.BeginFigure(new Point(o + c, o), true);
            g.LineTo(new Point(w - o, o));
            g.LineTo(new Point(w - o, h - o - c));
            g.LineTo(new Point(w - o - c, h - o));
            g.LineTo(new Point(o, h - o));
            g.LineTo(new Point(o, o + c));
            g.EndFigure(true);
        }

        var border = BorderBrush is null ? null : new Pen(BorderBrush, 1);
        context.DrawGeometry(Background, border, outline);

        if (ShowBrackets && AccentBrush is not null)
        {
            var pen = new Pen(AccentBrush, 1.5, lineCap: PenLineCap.Square);
            var l = BracketLength;

            // Top-right bracket
            context.DrawLine(pen, new Point(w - o - l, o), new Point(w - o, o));
            context.DrawLine(pen, new Point(w - o, o), new Point(w - o, o + l));

            // Bottom-left bracket
            context.DrawLine(pen, new Point(o, h - o - l), new Point(o, h - o));
            context.DrawLine(pen, new Point(o, h - o), new Point(o + l, h - o));

            // Accent on the chamfers
            context.DrawLine(pen, new Point(o + c, o), new Point(o, o + c));
            context.DrawLine(pen, new Point(w - o, h - o - c), new Point(w - o - c, h - o));
        }

        base.Render(context);
    }
}
