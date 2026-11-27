using System.Globalization;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;

namespace ByteOracle.Desktop.Controls;

/// <summary>An entity type around the vault core: label, validated categorical color, record count.</summary>
public sealed record CoreTypeNode(string Key, string Label, Color Color, int Count);

/// <summary>Relationship count between two entity types (by key).</summary>
public sealed record CoreTypeLink(string TypeA, string TypeB, int Count);

/// <summary>A record orbiting its type node.</summary>
public sealed record CoreSatellite(string TypeKey);

/// <summary>
/// Dashboard centrepiece: the vault at the centre, its entity types on a ring (node size grows with
/// the number of records), and the records themselves orbiting their type. Signal pulses travel only
/// along connections that lead to populated types, so motion always reflects real data.
/// Every node is direct-labelled, so color never carries identity alone.
/// </summary>
public sealed class OracleCore : AnimatedControl
{
    public static readonly StyledProperty<IReadOnlyList<CoreTypeNode>?> TypesProperty =
        AvaloniaProperty.Register<OracleCore, IReadOnlyList<CoreTypeNode>?>(nameof(Types));

    public static readonly StyledProperty<IReadOnlyList<CoreSatellite>?> SatellitesProperty =
        AvaloniaProperty.Register<OracleCore, IReadOnlyList<CoreSatellite>?>(nameof(Satellites));

    public static readonly StyledProperty<IReadOnlyList<CoreTypeLink>?> TypeLinksProperty =
        AvaloniaProperty.Register<OracleCore, IReadOnlyList<CoreTypeLink>?>(nameof(TypeLinks));

    public static readonly StyledProperty<string?> CenterLabelProperty =
        AvaloniaProperty.Register<OracleCore, string?>(nameof(CenterLabel));

    public static readonly StyledProperty<string?> RecordsLabelProperty =
        AvaloniaProperty.Register<OracleCore, string?>(nameof(RecordsLabel), "records");

    private static readonly Color Cyan = Color.Parse("#00E5FF");
    private static readonly Color Blue = Color.Parse("#1677FF");
    private static readonly IBrush Surface = new SolidColorBrush(Color.Parse("#101720"));
    private static readonly IBrush Frost = new SolidColorBrush(Color.Parse("#E6EEF5"));
    private static readonly IBrush Steel = new SolidColorBrush(Color.Parse("#8A9AAB"));
    private static readonly IBrush Slate = new SolidColorBrush(Color.Parse("#56657A"));
    private static readonly Pen RingPen = new(new SolidColorBrush(Color.Parse("#1B2633")), 1);
    private static readonly Pen TickPen = new(new SolidColorBrush(Color.Parse("#26364A")), 1);
    private static readonly Pen TickMajorPen = new(new SolidColorBrush(Color.Parse("#3A5068")), 1);
    private static readonly Typeface Display = new(new FontFamily("avares://ByteOracle/Assets/Fonts#Rajdhani"), FontStyle.Normal, FontWeight.SemiBold);
    private static readonly Typeface Mono = new(new FontFamily("avares://ByteOracle/Assets/Fonts#JetBrains Mono"));

    private readonly List<(Point Center, double Radius, CoreTypeNode Node)> _hitNodes = [];
    private Point? _pointer;

    static OracleCore()
    {
        AffectsRender<OracleCore>(TypesProperty, SatellitesProperty, TypeLinksProperty, CenterLabelProperty, RecordsLabelProperty);
    }

    public IReadOnlyList<CoreTypeNode>? Types
    {
        get => GetValue(TypesProperty);
        set => SetValue(TypesProperty, value);
    }

    public IReadOnlyList<CoreSatellite>? Satellites
    {
        get => GetValue(SatellitesProperty);
        set => SetValue(SatellitesProperty, value);
    }

    /// <summary>Relationships between entity types, drawn as chords whose width follows the count.</summary>
    public IReadOnlyList<CoreTypeLink>? TypeLinks
    {
        get => GetValue(TypeLinksProperty);
        set => SetValue(TypeLinksProperty, value);
    }

    public string? CenterLabel
    {
        get => GetValue(CenterLabelProperty);
        set => SetValue(CenterLabelProperty, value);
    }

    /// <summary>Localized unit shown in the hover readout, e.g. "records".</summary>
    public string? RecordsLabel
    {
        get => GetValue(RecordsLabelProperty);
        set => SetValue(RecordsLabelProperty, value);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        _pointer = e.GetPosition(this);
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _pointer = null;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w < 80 || h < 80)
        {
            return;
        }

        // Transparent fill so the whole area receives pointer events.
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));

        var center = new Point(w / 2, h / 2);
        var outer = Math.Min(w, h) / 2 - 18;
        var ring = outer * 0.68;
        var t = Time;

        DrawInstrument(context, center, outer, t);

        var types = Types ?? [];
        _hitNodes.Clear();
        if (types.Count > 0)
        {
            var maxCount = Math.Max(1, types.Max(n => n.Count));
            DrawTypeLinks(context, center, ring, types);
            var satellitesByType = (Satellites ?? []).GroupBy(s => s.TypeKey).ToDictionary(g => g.Key, g => g.Count());

            for (var i = 0; i < types.Count; i++)
            {
                var node = types[i];
                var angle = -Math.PI / 2 + i * 2 * Math.PI / types.Count;
                var pos = center + new Vector(Math.Cos(angle), Math.Sin(angle)) * ring;
                var radius = 9 + 9 * Math.Sqrt(node.Count / (double)maxCount) * (node.Count > 0 ? 1 : 0);

                DrawConnection(context, center, pos, node, i, t);
                DrawSatellites(context, pos, radius, node, satellitesByType.GetValueOrDefault(node.Key), t + i);
                DrawTypeNode(context, pos, radius, node, angle);
                _hitNodes.Add((pos, Math.Max(radius, 14), node));
            }
        }

        DrawVault(context, center, t);
        DrawHover(context);
    }

    private static void DrawInstrument(DrawingContext context, Point center, double outer, double t)
    {
        context.DrawEllipse(null, RingPen, center, outer, outer);
        context.DrawEllipse(null, RingPen, center, outer * 0.68, outer * 0.68);
        context.DrawEllipse(null, new Pen(RingPen.Brush, 1, new DashStyle([2, 6], 0)), center, outer * 0.34, outer * 0.34);

        // Bearing ticks every 5°, longer every 30°.
        for (var deg = 0; deg < 360; deg += 5)
        {
            var a = deg * Math.PI / 180;
            var dir = new Vector(Math.Cos(a), Math.Sin(a));
            var major = deg % 30 == 0;
            context.DrawLine(major ? TickMajorPen : TickPen, center + dir * (outer - (major ? 9 : 4)), center + dir * outer);
        }

        // Slow scanning sweep: a filled wedge that fades out behind a bright leading edge.
        var sweep = t * 0.45 % (2 * Math.PI);
        var inner = outer * 0.36;
        var reach = outer - 10;
        const int slices = 28;
        const double span = 0.75;
        for (var k = 0; k < slices; k++)
        {
            var a0 = sweep - k * span / slices;
            var a1 = sweep - (k + 1) * span / slices;
            var alpha = (byte)(38 * Math.Pow(1 - k / (double)slices, 1.6));
            var slice = new StreamGeometry();
            using (var g = slice.Open())
            {
                g.BeginFigure(center + Dir(a0) * inner, true);
                g.LineTo(center + Dir(a0) * reach);
                g.LineTo(center + Dir(a1) * reach);
                g.LineTo(center + Dir(a1) * inner);
                g.EndFigure(true);
            }

            context.DrawGeometry(new SolidColorBrush(Color.FromArgb(alpha, Cyan.R, Cyan.G, Cyan.B)), null, slice);
        }

        context.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(150, Cyan.R, Cyan.G, Cyan.B)), 1.2), center + Dir(sweep) * inner, center + Dir(sweep) * reach);
    }

    private static void DrawConnection(DrawingContext context, Point from, Point to, CoreTypeNode node, int index, double t)
    {
        var populated = node.Count > 0;
        var line = populated
            ? new Pen(new SolidColorBrush(Color.FromArgb(110, Blue.R, Blue.G, Blue.B)), 1.2)
            : new Pen(new SolidColorBrush(Color.FromArgb(70, Blue.R, Blue.G, Blue.B)), 1, new DashStyle([3, 5], 0));
        context.DrawLine(line, from, to);

        if (!populated)
        {
            return;
        }

        // Two pulses per populated connection, travelling outward from the vault.
        for (var p = 0; p < 2; p++)
        {
            var phase = (t * 0.35 + index * 0.17 + p * 0.5) % 1.0;
            var pos = from + (to - from) * phase;
            var fade = Math.Sin(phase * Math.PI);
            context.DrawEllipse(new SolidColorBrush(Color.FromArgb((byte)(230 * fade), Cyan.R, Cyan.G, Cyan.B)), null, pos, 2.2, 2.2);
            context.DrawEllipse(new SolidColorBrush(Color.FromArgb((byte)(50 * fade), Cyan.R, Cyan.G, Cyan.B)), null, pos, 6, 6);
        }
    }

    private static void DrawSatellites(DrawingContext context, Point pos, double radius, CoreTypeNode node, int count, double t)
    {
        if (count == 0)
        {
            return;
        }

        var brush = new SolidColorBrush(node.Color);
        var orbit = radius + 9;
        var shown = Math.Min(count, 24);
        for (var s = 0; s < shown; s++)
        {
            var a = t * 0.25 + s * 2 * Math.PI / shown;
            var r = orbit + s % 3 * 4;
            context.DrawEllipse(brush, null, pos + new Vector(Math.Cos(a), Math.Sin(a)) * r, 1.8, 1.8);
        }
    }

    private static void DrawTypeNode(DrawingContext context, Point pos, double radius, CoreTypeNode node, double angle)
    {
        var color = new SolidColorBrush(node.Color);
        context.DrawEllipse(Surface, new Pen(color, 1.5), pos, radius, radius);
        context.DrawEllipse(color, null, pos, node.Count > 0 ? 3.2 : 2, node.Count > 0 ? 3.2 : 2);

        // Labels sit outside the ring, on the side away from the vault.
        var label = new FormattedText(node.Label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Display, 13.5, Frost);
        var count = new FormattedText(node.Count.ToString("N0", CultureInfo.CurrentCulture), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Mono, 10.5, Steel);
        var dir = new Vector(Math.Cos(angle), Math.Sin(angle));
        var anchor = pos + dir * (radius + 22);
        var blockHeight = label.Height + count.Height - 2;
        double x = Math.Abs(dir.X) < 0.3 ? anchor.X - Math.Max(label.Width, count.Width) / 2 : dir.X > 0 ? anchor.X : anchor.X - Math.Max(label.Width, count.Width);
        var y = anchor.Y - blockHeight / 2;
        var align = Math.Abs(dir.X) < 0.3 ? 0.5 : dir.X > 0 ? 0 : 1;
        var width = Math.Max(label.Width, count.Width);
        context.DrawText(label, new Point(x + (width - label.Width) * align, y));
        context.DrawText(count, new Point(x + (width - count.Width) * align, y + label.Height - 2));
    }

    private void DrawVault(DrawingContext context, Point center, double t)
    {
        var breathe = 0.5 + 0.5 * Math.Sin(t * 1.6);
        var cyan = new SolidColorBrush(Cyan);
        context.DrawEllipse(new SolidColorBrush(Color.FromArgb((byte)(26 + 26 * breathe), Cyan.R, Cyan.G, Cyan.B)), null, center, 30, 30);

        var hex = new StreamGeometry();
        using (var g = hex.Open())
        {
            for (var i = 0; i < 6; i++)
            {
                var a = Math.PI / 6 + i * Math.PI / 3;
                var p = center + new Vector(Math.Cos(a), Math.Sin(a)) * 19;
                if (i == 0)
                {
                    g.BeginFigure(p, true);
                }
                else
                {
                    g.LineTo(p);
                }
            }

            g.EndFigure(true);
        }

        context.DrawGeometry(Surface, new Pen(cyan, 1.6), hex);
        context.DrawEllipse(cyan, null, center, 4.5, 4.5);

        if (!string.IsNullOrEmpty(CenterLabel))
        {
            var text = new FormattedText(CenterLabel, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Display, 14, Frost);
            var box = new Rect(center.X - text.Width / 2 - 8, center.Y + 30, text.Width + 16, text.Height + 2);
            context.FillRectangle(Surface, box);
            context.DrawText(text, new Point(box.X + 8, box.Y + 1));
        }
    }

    private static Vector Dir(double angle) => new(Math.Cos(angle), Math.Sin(angle));

    /// <summary>Curved chords between type nodes (bowed towards the centre); loops for links within a type.</summary>
    private void DrawTypeLinks(DrawingContext context, Point center, double ring, IReadOnlyList<CoreTypeNode> types)
    {
        var links = TypeLinks;
        if (links is null || links.Count == 0)
        {
            return;
        }

        var index = types.Select((t, i) => (t.Key, i)).ToDictionary(p => p.Key, p => p.i);
        var max = Math.Max(1, links.Max(l => l.Count));
        Point Position(int i) => center + Dir(-Math.PI / 2 + i * 2 * Math.PI / types.Count) * ring;

        foreach (var link in links)
        {
            if (!index.TryGetValue(link.TypeA, out var ia) || !index.TryGetValue(link.TypeB, out var ib))
            {
                continue;
            }

            var weight = link.Count / (double)max;
            var pen = new Pen(new SolidColorBrush(Color.FromArgb((byte)(70 + 120 * weight), Blue.R, Blue.G, Blue.B)), 1 + 3 * weight);
            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                if (ia == ib)
                {
                    var p = Position(ia);
                    var outward = Dir(-Math.PI / 2 + ia * 2 * Math.PI / types.Count);
                    var side = new Vector(-outward.Y, outward.X);
                    g.BeginFigure(p, false);
                    g.CubicBezierTo(p + outward * 46 + side * 26, p + outward * 46 - side * 26, p);
                    g.EndFigure(false);
                }
                else
                {
                    var a = Position(ia);
                    var b = Position(ib);
                    var mid = new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2);
                    var control = mid + (center - mid) * 0.55;
                    g.BeginFigure(a, false);
                    g.QuadraticBezierTo(control, b);
                    g.EndFigure(false);
                }
            }

            context.DrawGeometry(null, pen, geometry);
        }
    }

    private void DrawHover(DrawingContext context)
    {
        if (_pointer is not { } pointer)
        {
            return;
        }

        foreach (var (pos, radius, node) in _hitNodes)
        {
            if (Point.Distance(pointer, pos) > radius + 6)
            {
                continue;
            }

            context.DrawEllipse(null, new Pen(new SolidColorBrush(Cyan), 1, new DashStyle([2, 3], 0)), pos, radius + 6, radius + 6);
            var text = new FormattedText(
                $"{node.Label}  {node.Count.ToString("N0", CultureInfo.CurrentCulture)} {RecordsLabel}",
                CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Mono, 11, Frost);
            var box = new Rect(pointer.X + 14, pointer.Y + 10, text.Width + 16, text.Height + 10);
            if (box.Right > Bounds.Width)
            {
                box = box.WithX(pointer.X - box.Width - 14);
            }

            context.FillRectangle(new SolidColorBrush(Color.Parse("#16202B")), box);
            context.DrawRectangle(new Pen(new SolidColorBrush(Color.Parse("#2A3B4F")), 1), box);
            context.FillRectangle(new SolidColorBrush(node.Color), new Rect(box.X, box.Y, 2, box.Height));
            context.DrawText(text, new Point(box.X + 9, box.Y + 5));
            return;
        }
    }
}
