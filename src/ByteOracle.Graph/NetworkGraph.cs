using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;

namespace ByteOracle.Graph;

/// <summary>
/// Interactive relationship network. Wheel zooms around the cursor, dragging empty space pans,
/// dragging a node moves it, a click selects, a double-click raises <see cref="NodeActivated"/>.
/// The force layout animates only until it settles; with <see cref="AnimateLayout"/> off it is
/// computed in one go. Hovering a node highlights its neighbours and shows their link labels.
/// </summary>
public sealed class NetworkGraph : Control
{
    public static readonly StyledProperty<IReadOnlyList<GraphNodeModel>?> NodesProperty =
        AvaloniaProperty.Register<NetworkGraph, IReadOnlyList<GraphNodeModel>?>(nameof(Nodes));

    public static readonly StyledProperty<IReadOnlyList<GraphEdgeModel>?> EdgesProperty =
        AvaloniaProperty.Register<NetworkGraph, IReadOnlyList<GraphEdgeModel>?>(nameof(Edges));

    public static readonly StyledProperty<Guid?> SelectedIdProperty =
        AvaloniaProperty.Register<NetworkGraph, Guid?>(nameof(SelectedId), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<IReadOnlyList<Guid>?> HighlightedEdgesProperty =
        AvaloniaProperty.Register<NetworkGraph, IReadOnlyList<Guid>?>(nameof(HighlightedEdges));

    public static readonly StyledProperty<bool> AnimateLayoutProperty =
        AvaloniaProperty.Register<NetworkGraph, bool>(nameof(AnimateLayout), true);

    public static readonly StyledProperty<FontFamily> LabelFontProperty =
        AvaloniaProperty.Register<NetworkGraph, FontFamily>(nameof(LabelFont), FontFamily.Default);

    public static readonly StyledProperty<FontFamily> IconFontProperty =
        AvaloniaProperty.Register<NetworkGraph, FontFamily>(nameof(IconFont), FontFamily.Default);

    public static readonly StyledProperty<IBrush> TextBrushProperty =
        AvaloniaProperty.Register<NetworkGraph, IBrush>(nameof(TextBrush), Brushes.White);

    public static readonly StyledProperty<IBrush> MutedBrushProperty =
        AvaloniaProperty.Register<NetworkGraph, IBrush>(nameof(MutedBrush), Brushes.Gray);

    public static readonly StyledProperty<IBrush> SurfaceBrushProperty =
        AvaloniaProperty.Register<NetworkGraph, IBrush>(nameof(SurfaceBrush), Brushes.Black);

    public static readonly StyledProperty<Color> AccentColorProperty =
        AvaloniaProperty.Register<NetworkGraph, Color>(nameof(AccentColor), Color.Parse("#00E5FF"));

    private const double MinScale = 0.15;
    private const double MaxScale = 3.5;
    private const double FrameSeconds = 1.0 / 45;

    private readonly ForceLayout _layout = new();
    private Dictionary<Guid, GraphNodeModel> _nodes = [];
    private Dictionary<Guid, HashSet<Guid>> _neighbours = [];
    private Dictionary<Guid, int> _degree = [];
    private double _scale = 1;
    private Vector _offset;
    private bool _userMovedView;
    private bool _running;
    private TimeSpan _lastFrame;
    private Guid? _hover;
    private Guid? _dragNode;
    private Point? _panStart;
    private Vector _panOrigin;
    private Point _pressPoint;
    private bool _moved;

    static NetworkGraph()
    {
        ClipToBoundsProperty.OverrideDefaultValue<NetworkGraph>(true);
        FocusableProperty.OverrideDefaultValue<NetworkGraph>(true);
        AffectsRender<NetworkGraph>(SelectedIdProperty, HighlightedEdgesProperty, TextBrushProperty, MutedBrushProperty, SurfaceBrushProperty, AccentColorProperty, LabelFontProperty, IconFontProperty);
    }

    /// <summary>Raised on double-click (or Enter) on a node.</summary>
    public event EventHandler<Guid>? NodeActivated;

    public IReadOnlyList<GraphNodeModel>? Nodes { get => GetValue(NodesProperty); set => SetValue(NodesProperty, value); }

    public IReadOnlyList<GraphEdgeModel>? Edges { get => GetValue(EdgesProperty); set => SetValue(EdgesProperty, value); }

    public Guid? SelectedId { get => GetValue(SelectedIdProperty); set => SetValue(SelectedIdProperty, value); }

    /// <summary>Edges drawn emphasised (e.g. a found path).</summary>
    public IReadOnlyList<Guid>? HighlightedEdges { get => GetValue(HighlightedEdgesProperty); set => SetValue(HighlightedEdgesProperty, value); }

    public bool AnimateLayout { get => GetValue(AnimateLayoutProperty); set => SetValue(AnimateLayoutProperty, value); }

    public FontFamily LabelFont { get => GetValue(LabelFontProperty); set => SetValue(LabelFontProperty, value); }

    public FontFamily IconFont { get => GetValue(IconFontProperty); set => SetValue(IconFontProperty, value); }

    public IBrush TextBrush { get => GetValue(TextBrushProperty); set => SetValue(TextBrushProperty, value); }

    public IBrush MutedBrush { get => GetValue(MutedBrushProperty); set => SetValue(MutedBrushProperty, value); }

    public IBrush SurfaceBrush { get => GetValue(SurfaceBrushProperty); set => SetValue(SurfaceBrushProperty, value); }

    public Color AccentColor { get => GetValue(AccentColorProperty); set => SetValue(AccentColorProperty, value); }

    /// <summary>True while the layout is still moving (for tests and status display).</summary>
    public bool IsSimulating => !_layout.IsSettled;

    /// <summary>Screen position of a node, for tests and overlays.</summary>
    public Point? NodePosition(Guid id) => _layout.Bodies.TryGetValue(id, out var b) ? ToScreen(b.X, b.Y) : null;

    /// <summary>Zooms and pans so every node is visible.</summary>
    public void FitToView()
    {
        if (_layout.Bodies.Count == 0 || Bounds.Width < 10 || Bounds.Height < 10)
        {
            return;
        }

        var xs = _layout.Bodies.Values.Select(b => b.X).ToList();
        var ys = _layout.Bodies.Values.Select(b => b.Y).ToList();
        var width = Math.Max(1, xs.Max() - xs.Min());
        var height = Math.Max(1, ys.Max() - ys.Min());
        _scale = Math.Clamp(Math.Min((Bounds.Width - 160) / width, (Bounds.Height - 140) / height), MinScale, 1.4);
        var cx = (xs.Max() + xs.Min()) / 2;
        var cy = (ys.Max() + ys.Min()) / 2;
        _offset = new Vector(Bounds.Width / 2 - cx * _scale, Bounds.Height / 2 - cy * _scale);
        _userMovedView = false;
        InvalidateVisual();
    }

    /// <summary>Centres the view on a node without changing zoom.</summary>
    public void CenterOn(Guid id)
    {
        if (_layout.Bodies.TryGetValue(id, out var b))
        {
            _offset = new Vector(Bounds.Width / 2 - b.X * _scale, Bounds.Height / 2 - b.Y * _scale);
            InvalidateVisual();
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == NodesProperty || change.Property == EdgesProperty)
        {
            Rebuild();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        StartLoop();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _running = false;
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (!_userMovedView)
        {
            FitToView();
        }
    }

    private void Rebuild()
    {
        var nodes = Nodes ?? [];
        var edges = (Edges ?? []).Where(e => e.SourceId != e.TargetId).ToList();
        _nodes = nodes.ToDictionary(n => n.Id);
        edges = edges.Where(e => _nodes.ContainsKey(e.SourceId) && _nodes.ContainsKey(e.TargetId)).ToList();
        _neighbours = nodes.ToDictionary(n => n.Id, _ => new HashSet<Guid>());
        foreach (var e in edges)
        {
            _neighbours[e.SourceId].Add(e.TargetId);
            _neighbours[e.TargetId].Add(e.SourceId);
        }

        _degree = _neighbours.ToDictionary(p => p.Key, p => p.Value.Count);
        _layout.SetGraph([.. nodes.Select(n => n.Id)], [.. edges.Select(e => (e.SourceId, e.TargetId))]);
        if (!AnimateLayout)
        {
            _layout.RunToRest();
            if (!_userMovedView)
            {
                FitToView();
            }
        }

        StartLoop();
        InvalidateVisual();
    }

    private void StartLoop()
    {
        if (_running || !AnimateLayout || _layout.IsSettled || TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        _running = true;
        top.RequestAnimationFrame(OnFrame);
    }

    private void OnFrame(TimeSpan time)
    {
        if (!_running)
        {
            return;
        }

        if ((time - _lastFrame).TotalSeconds >= FrameSeconds)
        {
            _lastFrame = time;
            _layout.Step();
            if (_layout.IsSettled && !_userMovedView)
            {
                FitToView();
            }

            InvalidateVisual();
        }

        if (_layout.IsSettled && _dragNode is null)
        {
            _running = false;
            return;
        }

        TopLevel.GetTopLevel(this)?.RequestAnimationFrame(OnFrame);
    }

    // ------------------------------------------------------------------ geometry

    private Point ToScreen(double x, double y) => new(x * _scale + _offset.X, y * _scale + _offset.Y);

    private Point ToWorld(Point p) => new((p.X - _offset.X) / _scale, (p.Y - _offset.Y) / _scale);

    private double Radius(Guid id) => (13 + Math.Min(9, Math.Sqrt(_degree.GetValueOrDefault(id)) * 3)) * Math.Clamp(_scale, 0.6, 1.3);

    private Guid? HitNode(Point screen)
    {
        Guid? best = null;
        var bestDistance = double.MaxValue;
        foreach (var (id, body) in _layout.Bodies)
        {
            var d = Point.Distance(screen, ToScreen(body.X, body.Y));
            if (d <= Radius(id) + 4 && d < bestDistance)
            {
                best = id;
                bestDistance = d;
            }
        }

        return best;
    }

    // ------------------------------------------------------------------ input

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var anchor = e.GetPosition(this);
        var world = ToWorld(anchor);
        _scale = Math.Clamp(_scale * Math.Pow(1.15, e.Delta.Y), MinScale, MaxScale);
        _offset = new Vector(anchor.X - world.X * _scale, anchor.Y - world.Y * _scale);
        _userMovedView = true;
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var point = e.GetPosition(this);
        _pressPoint = point;
        _moved = false;
        var hit = HitNode(point);
        if (hit is { } id && e.ClickCount >= 2)
        {
            NodeActivated?.Invoke(this, id);
            e.Handled = true;
            return;
        }

        if (hit is { } node)
        {
            _dragNode = node;
            _layout.Bodies[node].IsFixed = true;
        }
        else
        {
            _panStart = point;
            _panOrigin = _offset;
        }

        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var point = e.GetPosition(this);
        if (Point.Distance(point, _pressPoint) > 3)
        {
            _moved = true;
        }

        if (_dragNode is { } id && _layout.Bodies.TryGetValue(id, out var body))
        {
            var world = ToWorld(point);
            body.X = world.X;
            body.Y = world.Y;
            _layout.Reheat(0.25);
            StartLoop();
            InvalidateVisual();
            return;
        }

        if (_panStart is { } start)
        {
            _offset = _panOrigin + (point - start);
            _userMovedView = true;
            InvalidateVisual();
            return;
        }

        var hover = HitNode(point);
        if (hover != _hover)
        {
            _hover = hover;
            Cursor = hover is null ? Cursor.Default : new Cursor(StandardCursorType.Hand);
            InvalidateVisual();
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_dragNode is { } id)
        {
            if (_layout.Bodies.TryGetValue(id, out var body))
            {
                body.IsFixed = false;
            }

            if (!_moved)
            {
                SelectedId = id;
            }
            else
            {
                _userMovedView = true;
            }
        }
        else if (_panStart is not null && !_moved)
        {
            SelectedId = null;
        }

        _dragNode = null;
        _panStart = null;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (_hover is not null)
        {
            _hover = null;
            InvalidateVisual();
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Enter && SelectedId is { } id)
        {
            NodeActivated?.Invoke(this, id);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            SelectedId = null;
            e.Handled = true;
        }
    }

    // ------------------------------------------------------------------ rendering

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (_nodes.Count == 0)
        {
            return;
        }

        var path = HighlightedEdges is { Count: > 0 } h ? h.ToHashSet() : null;
        var pathNodes = path is null ? null : (Edges ?? []).Where(e => path.Contains(e.Id)).SelectMany(e => new[] { e.SourceId, e.TargetId }).ToHashSet();

        // A shown path takes priority over selection; hovering still highlights a neighbourhood.
        var focus = path is null ? _hover ?? SelectedId : _hover;
        var focusSet = focus is { } f && _neighbours.TryGetValue(f, out var near) ? new HashSet<Guid>(near) { f } : null;
        var accent = AccentColor;

        // Edges first, so nodes sit on top.
        foreach (var edge in Edges ?? [])
        {
            if (!_layout.Bodies.TryGetValue(edge.SourceId, out var sb) || !_layout.Bodies.TryGetValue(edge.TargetId, out var tb))
            {
                continue;
            }

            var a = ToScreen(sb.X, sb.Y);
            var b = ToScreen(tb.X, tb.Y);
            var onPath = path?.Contains(edge.Id) == true;
            var touchesFocus = focus is not null && (edge.SourceId == focus || edge.TargetId == focus);
            var dimmed = focusSet is not null ? !touchesFocus : path is not null && !onPath;
            var color = onPath ? accent : edge.Color;
            var alpha = onPath ? (byte)255 : dimmed ? (byte)35 : touchesFocus ? (byte)230 : (byte)140;
            var width = onPath ? 3.2 : 0.8 + edge.Confidence / 100.0 * 1.6;
            var pen = new Pen(new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B)), width * Math.Clamp(_scale, 0.6, 1.2),
                edge.IsDashed ? new DashStyle([3, 3], 0) : null);

            // Trim to the node rims so arrowheads stay visible.
            var dir = b - a;
            var length = Math.Sqrt(dir.X * dir.X + dir.Y * dir.Y);
            if (length < 1)
            {
                continue;
            }

            var unit = dir / length;
            var start = a + unit * Radius(edge.SourceId);
            var end = b - unit * (Radius(edge.TargetId) + 2);
            if (onPath)
            {
                context.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(60, accent.R, accent.G, accent.B)), 9), start, end);
            }

            context.DrawLine(pen, start, end);
            if (edge.IsDirected)
            {
                DrawArrow(context, end, unit, pen.Brush!, 7 * Math.Clamp(_scale, 0.7, 1.2));
            }

            if ((onPath || (touchesFocus && (path is null || focus == _hover))) && !string.IsNullOrEmpty(edge.Label))
            {
                var mid = new Point((start.X + end.X) / 2, (start.Y + end.Y) / 2);
                DrawPill(context, edge.Label, mid, 10.5, TextBrush, Color.FromArgb(230, 16, 23, 32));
            }
        }

        var showAllLabels = _scale >= 0.7;
        foreach (var (id, node) in _nodes)
        {
            if (!_layout.Bodies.TryGetValue(id, out var body))
            {
                continue;
            }

            var p = ToScreen(body.X, body.Y);
            var r = Radius(id);
            var dimmed = focusSet is not null ? !focusSet.Contains(id) : pathNodes is not null && !pathNodes.Contains(id);
            var selected = SelectedId == id;
            var color = node.Color;
            var stroke = new Pen(new SolidColorBrush(Color.FromArgb(dimmed ? (byte)70 : (byte)255, color.R, color.G, color.B)), selected ? 2.4 : 1.6);
            var fill = SurfaceBrush;

            if (selected)
            {
                context.DrawEllipse(new SolidColorBrush(Color.FromArgb(40, accent.R, accent.G, accent.B)), null, p, r + 10, r + 10);
                context.DrawEllipse(null, new Pen(new SolidColorBrush(accent), 1.2), p, r + 6, r + 6);
            }

            if (node.Shape == GraphNodeShape.Chamfered)
            {
                var c = r * 0.45;
                var g = new StreamGeometry();
                using (var s = g.Open())
                {
                    s.BeginFigure(new Point(p.X - r + c, p.Y - r), true);
                    s.LineTo(new Point(p.X + r, p.Y - r));
                    s.LineTo(new Point(p.X + r, p.Y + r - c));
                    s.LineTo(new Point(p.X + r - c, p.Y + r));
                    s.LineTo(new Point(p.X - r, p.Y + r));
                    s.LineTo(new Point(p.X - r, p.Y - r + c));
                    s.EndFigure(true);
                }

                context.DrawGeometry(fill, stroke, g);
            }
            else if (node.Image is { } image)
            {
                // Photo cropped to a circle (centre square of the image), ring drawn on top.
                var box = new Rect(p.X - r, p.Y - r, r * 2, r * 2);
                var size = image.Size;
                var side = Math.Min(size.Width, size.Height);
                var source = new Rect((size.Width - side) / 2, (size.Height - side) / 2, side, side);
                context.DrawEllipse(fill, null, p, r, r);
                using (context.PushGeometryClip(new EllipseGeometry(box)))
                using (context.PushOpacity(dimmed ? 0.3 : 1))
                {
                    context.DrawImage(image, source, box);
                }

                context.DrawEllipse(null, stroke, p, r, r);
            }
            else
            {
                context.DrawEllipse(fill, stroke, p, r, r);
            }

            if (!string.IsNullOrEmpty(node.Glyph) && (node.Image is null || node.Shape != GraphNodeShape.Circle))
            {
                var glyph = new FormattedText(node.Glyph, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(IconFont), r * 0.95,
                    new SolidColorBrush(Color.FromArgb(dimmed ? (byte)80 : (byte)255, color.R, color.G, color.B)));
                context.DrawText(glyph, new Point(p.X - glyph.Width / 2, p.Y - glyph.Height / 2));
            }

            var labelled = showAllLabels || selected || id == _hover || focusSet?.Contains(id) == true || pathNodes?.Contains(id) == true;
            if (labelled && !dimmed)
            {
                DrawPill(context, node.Label, new Point(p.X, p.Y + r + 12), 12, TextBrush, Color.FromArgb(200, 8, 11, 16));
            }
        }
    }

    private static void DrawArrow(DrawingContext context, Point tip, Vector unit, IBrush brush, double size)
    {
        var normal = new Vector(-unit.Y, unit.X);
        var back = tip - unit * size;
        var g = new StreamGeometry();
        using (var s = g.Open())
        {
            s.BeginFigure(tip, true);
            s.LineTo(back + normal * (size * 0.55));
            s.LineTo(back - normal * (size * 0.55));
            s.EndFigure(true);
        }

        context.DrawGeometry(brush, null, g);
    }

    private void DrawPill(DrawingContext context, string text, Point center, double size, IBrush foreground, Color background)
    {
        var formatted = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(LabelFont), size, foreground);
        var box = new Rect(center.X - formatted.Width / 2 - 6, center.Y - formatted.Height / 2 - 2, formatted.Width + 12, formatted.Height + 4);
        context.FillRectangle(new SolidColorBrush(background), box);
        context.DrawText(formatted, new Point(box.X + 6, box.Y + 2));
    }
}
