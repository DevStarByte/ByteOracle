using System.Globalization;
using System.IO.Compression;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;

namespace ByteOracle.Graph;

/// <summary>A place on the map. <see cref="Count"/> sizes the marker (e.g. linked records).</summary>
public sealed record MapMarker(Guid Id, double Latitude, double Longitude, string Label, Color Color, int Count = 0);

/// <summary>A line between two markers.</summary>
public sealed record MapLink(Guid FromId, Guid ToId, Color Color);

/// <summary>
/// Offline world map: Natural Earth country outlines, lakes and place names drawn with Skia, no tiles and no
/// network. Pan by dragging, zoom with the wheel; markers can be selected, opened (double-click), and the
/// map reports clicks on empty ground as coordinates.
/// </summary>
public sealed class WorldMap : Control
{
    public static readonly StyledProperty<IReadOnlyList<MapMarker>?> MarkersProperty =
        AvaloniaProperty.Register<WorldMap, IReadOnlyList<MapMarker>?>(nameof(Markers));

    public static readonly StyledProperty<IReadOnlyList<MapLink>?> LinksProperty =
        AvaloniaProperty.Register<WorldMap, IReadOnlyList<MapLink>?>(nameof(Links));

    public static readonly StyledProperty<Guid?> SelectedIdProperty =
        AvaloniaProperty.Register<WorldMap, Guid?>(nameof(SelectedId), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<bool> IsPlacingProperty =
        AvaloniaProperty.Register<WorldMap, bool>(nameof(IsPlacing));

    public static readonly StyledProperty<FontFamily> LabelFontProperty =
        AvaloniaProperty.Register<WorldMap, FontFamily>(nameof(LabelFont), FontFamily.Default);

    public static readonly StyledProperty<FontFamily> MonoFontProperty =
        AvaloniaProperty.Register<WorldMap, FontFamily>(nameof(MonoFont), FontFamily.Default);

    public static readonly StyledProperty<IBrush> OceanBrushProperty =
        AvaloniaProperty.Register<WorldMap, IBrush>(nameof(OceanBrush), new SolidColorBrush(Color.Parse("#070C12")));

    public static readonly StyledProperty<IBrush> LandBrushProperty =
        AvaloniaProperty.Register<WorldMap, IBrush>(nameof(LandBrush), new SolidColorBrush(Color.Parse("#111A23")));

    public static readonly StyledProperty<IBrush> BorderBrushProperty =
        AvaloniaProperty.Register<WorldMap, IBrush>(nameof(BorderBrush), new SolidColorBrush(Color.Parse("#26384A")));

    public static readonly StyledProperty<IBrush> TextBrushProperty =
        AvaloniaProperty.Register<WorldMap, IBrush>(nameof(TextBrush), Brushes.White);

    public static readonly StyledProperty<IBrush> MutedBrushProperty =
        AvaloniaProperty.Register<WorldMap, IBrush>(nameof(MutedBrush), Brushes.Gray);

    public static readonly StyledProperty<Color> AccentColorProperty =
        AvaloniaProperty.Register<WorldMap, Color>(nameof(AccentColor), Color.Parse("#00E5FF"));

    /// <summary>World size in map units (Web Mercator square).</summary>
    private const double World = 1024;
    private const double MaxLatitude = 85.05;

    private static readonly Lazy<WorldMapData> Data = new(WorldMapData.Load);

    private double _scale = 1;      // screen pixels per map unit
    private Point _origin;          // map point shown at the top-left corner
    private bool _fitted;
    private Point? _dragStart;
    private Point _dragOrigin;
    private bool _dragged;
    private Point? _pointer;
    private Guid? _hover;
    private bool _userMoved;

    static WorldMap()
    {
        ClipToBoundsProperty.OverrideDefaultValue<WorldMap>(true);
        FocusableProperty.OverrideDefaultValue<WorldMap>(true);
        AffectsRender<WorldMap>(MarkersProperty, LinksProperty, SelectedIdProperty, IsPlacingProperty, OceanBrushProperty, LandBrushProperty,
            BorderBrushProperty, TextBrushProperty, MutedBrushProperty, AccentColorProperty, LabelFontProperty, MonoFontProperty);
    }

    /// <summary>A marker was double-clicked.</summary>
    public event EventHandler<Guid>? MarkerActivated;

    /// <summary>Empty ground was clicked (latitude, longitude).</summary>
    public event EventHandler<(double Latitude, double Longitude)>? MapClicked;

    public IReadOnlyList<MapMarker>? Markers { get => GetValue(MarkersProperty); set => SetValue(MarkersProperty, value); }

    public IReadOnlyList<MapLink>? Links { get => GetValue(LinksProperty); set => SetValue(LinksProperty, value); }

    public Guid? SelectedId { get => GetValue(SelectedIdProperty); set => SetValue(SelectedIdProperty, value); }

    /// <summary>Shows a crosshair cursor: the next click on the map places something.</summary>
    public bool IsPlacing { get => GetValue(IsPlacingProperty); set => SetValue(IsPlacingProperty, value); }

    public FontFamily LabelFont { get => GetValue(LabelFontProperty); set => SetValue(LabelFontProperty, value); }

    public FontFamily MonoFont { get => GetValue(MonoFontProperty); set => SetValue(MonoFontProperty, value); }

    public IBrush OceanBrush { get => GetValue(OceanBrushProperty); set => SetValue(OceanBrushProperty, value); }

    public IBrush LandBrush { get => GetValue(LandBrushProperty); set => SetValue(LandBrushProperty, value); }

    public IBrush BorderBrush { get => GetValue(BorderBrushProperty); set => SetValue(BorderBrushProperty, value); }

    public IBrush TextBrush { get => GetValue(TextBrushProperty); set => SetValue(TextBrushProperty, value); }

    public IBrush MutedBrush { get => GetValue(MutedBrushProperty); set => SetValue(MutedBrushProperty, value); }

    public Color AccentColor { get => GetValue(AccentColorProperty); set => SetValue(AccentColorProperty, value); }

    /// <summary>Zoom level for display: 1 = whole world across the view.</summary>
    public double Zoom => Bounds.Width > 0 ? _scale * World / Bounds.Width : 1;

    public static Point Project(double latitude, double longitude)
    {
        var lat = Math.Clamp(latitude, -MaxLatitude, MaxLatitude) * Math.PI / 180;
        var x = (longitude + 180) / 360 * World;
        var y = (1 - (Math.Asinh(Math.Tan(lat)) / Math.PI)) / 2 * World;
        return new Point(x, y);
    }

    public static (double Latitude, double Longitude) Unproject(Point p)
    {
        var lon = (p.X / World * 360) - 180;
        var lat = Math.Atan(Math.Sinh(Math.PI * (1 - (2 * p.Y / World)))) * 180 / Math.PI;
        return (lat, lon);
    }

    /// <summary>Frames all markers (or the whole world when there are none).</summary>
    public void FitToMarkers()
    {
        if (Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            _fitted = false;
            return;
        }

        var markers = Markers ?? [];
        if (markers.Count == 0)
        {
            FitRect(new Rect(0, World * 0.12, World, World * 0.62));
            return;
        }

        var points = markers.Select(m => Project(m.Latitude, m.Longitude)).ToList();
        var rect = new Rect(new Point(points.Min(p => p.X), points.Min(p => p.Y)), new Point(points.Max(p => p.X), points.Max(p => p.Y)));
        var minSide = World / 150; // about 2.5°: keep the region in view (the outlines are 1:50 million)
        rect = rect.Inflate(new Thickness(Math.Max(minSide, rect.Width * 0.35), Math.Max(minSide, rect.Height * 0.35)));
        FitRect(rect);
    }

    /// <summary>Centres the view on a marker without changing the zoom.</summary>
    public void CenterOn(double latitude, double longitude)
    {
        var p = Project(latitude, longitude);
        _origin = new Point(p.X - (Bounds.Width / 2 / _scale), p.Y - (Bounds.Height / 2 / _scale));
        Clamp();
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        context.FillRectangle(OceanBrush, bounds);
        if (!_fitted && bounds.Width > 0)
        {
            _fitted = true;
            FitToMarkers();
        }

        var data = Data.Value;
        DrawGraticule(context, bounds);

        using (context.PushTransform(Matrix.CreateTranslation(-_origin.X, -_origin.Y) * Matrix.CreateScale(_scale, _scale)))
        {
            context.DrawGeometry(LandBrush, new Pen(BorderBrush, 0.9 / _scale), data.Land);
            context.DrawGeometry(OceanBrush, null, data.Lakes);
        }

        DrawLabels(context, bounds, data);
        DrawLinks(context);
        DrawMarkers(context, bounds);
        DrawCursorPosition(context, bounds);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == MarkersProperty && !_userMoved)
        {
            // Frame the markers as they arrive, until the user has panned or zoomed.
            _fitted = false;
            InvalidateVisual();
        }

        if (change.Property == IsPlacingProperty)
        {
            Cursor = IsPlacing ? new Cursor(StandardCursorType.Cross) : Cursor.Default;
        }
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (!_fitted)
        {
            return;
        }

        // Keep the centre when the view is resized.
        var centre = new Point(_origin.X + (e.PreviousSize.Width / 2 / _scale), _origin.Y + (e.PreviousSize.Height / 2 / _scale));
        _origin = new Point(centre.X - (e.NewSize.Width / 2 / _scale), centre.Y - (e.NewSize.Height / 2 / _scale));
        Clamp();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        ZoomAt(e.GetPosition(this), e.Delta.Y > 0 ? 1.25 : 0.8);
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        Focus();
        var position = e.GetPosition(this);
        if (e.ClickCount == 2 && HitMarker(position) is { } activated)
        {
            MarkerActivated?.Invoke(this, activated.Id);
            e.Handled = true;
            return;
        }

        _dragStart = position;
        _dragOrigin = _origin;
        _dragged = false;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var position = e.GetPosition(this);
        _pointer = position;
        if (_dragStart is { } start && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            var delta = position - start;
            if (Math.Abs(delta.X) + Math.Abs(delta.Y) > 3)
            {
                _dragged = true;
            }

            _origin = new Point(_dragOrigin.X - (delta.X / _scale), _dragOrigin.Y - (delta.Y / _scale));
            _userMoved |= _dragged;
            Clamp();
        }
        else
        {
            var hover = HitMarker(position)?.Id;
            if (hover != _hover)
            {
                _hover = hover;
                Cursor = hover is not null ? new Cursor(StandardCursorType.Hand) : IsPlacing ? new Cursor(StandardCursorType.Cross) : Cursor.Default;
            }
        }

        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_dragStart is null)
        {
            return;
        }

        var position = e.GetPosition(this);
        _dragStart = null;
        e.Pointer.Capture(null);
        if (_dragged)
        {
            return;
        }

        if (HitMarker(position) is { } marker && !IsPlacing)
        {
            SelectedId = marker.Id;
        }
        else
        {
            var (lat, lon) = Unproject(ToMap(position));
            MapClicked?.Invoke(this, (Math.Clamp(lat, -MaxLatitude, MaxLatitude), Math.Clamp(lon, -180, 180)));
        }
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _pointer = null;
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var centre = new Point(Bounds.Width / 2, Bounds.Height / 2);
        switch (e.Key)
        {
            case Key.Add or Key.OemPlus:
                ZoomAt(centre, 1.25);
                break;
            case Key.Subtract or Key.OemMinus:
                ZoomAt(centre, 0.8);
                break;
            case Key.D0 or Key.NumPad0:
                FitToMarkers();
                InvalidateVisual();
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private Point ToScreen(Point map) => new((map.X - _origin.X) * _scale, (map.Y - _origin.Y) * _scale);

    private Point ToMap(Point screen) => new((screen.X / _scale) + _origin.X, (screen.Y / _scale) + _origin.Y);

    private void FitRect(Rect rect)
    {
        _scale = Math.Clamp(Math.Min(Bounds.Width / rect.Width, Bounds.Height / rect.Height), MinScale, MaxScale);
        _origin = new Point(rect.Center.X - (Bounds.Width / 2 / _scale), rect.Center.Y - (Bounds.Height / 2 / _scale));
        Clamp();
    }

    private double MinScale => Bounds.Width > 0 ? Math.Min(Bounds.Width, Bounds.Height * 1.6) / World * 0.9 : 0.1;

    private static double MaxScale => 4096;

    private void ZoomAt(Point screen, double factor)
    {
        _userMoved = true;
        var anchor = ToMap(screen);
        _scale = Math.Clamp(_scale * factor, MinScale, MaxScale);
        _origin = new Point(anchor.X - (screen.X / _scale), anchor.Y - (screen.Y / _scale));
        Clamp();
        InvalidateVisual();
    }

    private void Clamp()
    {
        var viewW = Bounds.Width / _scale;
        var viewH = Bounds.Height / _scale;
        var x = viewW >= World ? (World - viewW) / 2 : Math.Clamp(_origin.X, 0, World - viewW);
        var y = viewH >= World ? (World - viewH) / 2 : Math.Clamp(_origin.Y, 0, World - viewH);
        _origin = new Point(x, y);
    }

    private static double MarkerRadius(MapMarker m) => 6 + Math.Min(8, Math.Sqrt(Math.Max(0, m.Count)) * 2);

    private MapMarker? HitMarker(Point screen)
    {
        MapMarker? best = null;
        var bestDistance = double.MaxValue;
        foreach (var m in Markers ?? [])
        {
            var p = ToScreen(Project(m.Latitude, m.Longitude));
            var d = Math.Sqrt(Math.Pow(p.X - screen.X, 2) + Math.Pow(p.Y - screen.Y, 2));
            if (d <= MarkerRadius(m) + 5 && d < bestDistance)
            {
                best = m;
                bestDistance = d;
            }
        }

        return best;
    }

    private void DrawGraticule(DrawingContext context, Rect bounds)
    {
        var step = Zoom switch { < 3 => 30, < 12 => 10, < 60 => 5, _ => 1 };
        var pen = new Pen(new SolidColorBrush(Color.FromArgb(22, AccentColor.R, AccentColor.G, AccentColor.B)), 1);
        for (var lon = -180; lon <= 180; lon += step)
        {
            var x = ToScreen(Project(0, lon)).X;
            if (x >= 0 && x <= bounds.Width)
            {
                context.DrawLine(pen, new Point(x, 0), new Point(x, bounds.Height));
            }
        }

        for (var lat = -80; lat <= 80; lat += step)
        {
            var y = ToScreen(Project(lat, 0)).Y;
            if (y >= 0 && y <= bounds.Height)
            {
                context.DrawLine(pen, new Point(0, y), new Point(bounds.Width, y));
            }
        }
    }

    private void DrawLabels(DrawingContext context, Rect bounds, WorldMapData data)
    {
        var zoom = Zoom;
        var countryRank = zoom switch { < 1.5 => 2, < 3 => 3, < 6 => 5, _ => 9 };
        var placeRank = zoom switch { < 4 => -1, < 10 => 1, < 25 => 3, < 60 => 6, _ => 10 };
        var faint = new SolidColorBrush(Color.FromArgb(150, 160, 178, 196));
        foreach (var label in data.Countries)
        {
            if (label.Rank > countryRank)
            {
                continue;
            }

            var p = ToScreen(Project(label.Latitude, label.Longitude));
            if (bounds.Inflate(40).Contains(p))
            {
                var text = new FormattedText(label.Name, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(LabelFont, FontStyle.Normal, FontWeight.SemiBold), 11, faint);
                context.DrawText(text, new Point(p.X - (text.Width / 2), p.Y - (text.Height / 2)));
            }
        }

        if (placeRank < 0)
        {
            return;
        }

        foreach (var place in data.Places)
        {
            if (place.Rank > placeRank)
            {
                continue;
            }

            var p = ToScreen(Project(place.Latitude, place.Longitude));
            if (!bounds.Contains(p))
            {
                continue;
            }

            context.DrawEllipse(faint, null, p, 1.8, 1.8);
            var text = new FormattedText(place.Name, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(LabelFont), 10.5, faint);
            context.DrawText(text, new Point(p.X + 5, p.Y - (text.Height / 2)));
        }
    }

    private void DrawLinks(DrawingContext context)
    {
        var markers = (Markers ?? []).ToDictionary(m => m.Id);
        foreach (var link in Links ?? [])
        {
            if (markers.TryGetValue(link.FromId, out var a) && markers.TryGetValue(link.ToId, out var b))
            {
                var pen = new Pen(new SolidColorBrush(Color.FromArgb(170, link.Color.R, link.Color.G, link.Color.B)), 1.4, new DashStyle([4, 3], 0));
                context.DrawLine(pen, ToScreen(Project(a.Latitude, a.Longitude)), ToScreen(Project(b.Latitude, b.Longitude)));
            }
        }
    }

    private void DrawMarkers(DrawingContext context, Rect bounds)
    {
        var accent = AccentColor;
        var all = Markers ?? [];
        var visible = all.Select(m => (Marker: m, Point: ToScreen(Project(m.Latitude, m.Longitude))))
            .Where(v => bounds.Inflate(30).Contains(v.Point)).ToList();

        // Markers: the selected one is drawn last, on top.
        foreach (var (m, p) in visible.OrderBy(v => v.Marker.Id == SelectedId))
        {
            var r = MarkerRadius(m);
            if (m.Id == SelectedId)
            {
                context.DrawEllipse(new SolidColorBrush(Color.FromArgb(45, accent.R, accent.G, accent.B)), null, p, r + 11, r + 11);
                context.DrawEllipse(null, new Pen(new SolidColorBrush(accent), 1.3), p, r + 6, r + 6);
            }

            context.DrawEllipse(new SolidColorBrush(Color.FromArgb(70, m.Color.R, m.Color.G, m.Color.B)), null, p, r + 3, r + 3);
            context.DrawEllipse(new SolidColorBrush(m.Color), new Pen(new SolidColorBrush(Color.FromRgb(8, 11, 16)), 1.5), p, r, r);
            if (m.Count > 0)
            {
                var count = new FormattedText(m.Count.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface(MonoFont, FontStyle.Normal, FontWeight.Bold), Math.Max(9, r * 0.95), new SolidColorBrush(Color.FromRgb(8, 11, 16)));
                context.DrawText(count, new Point(p.X - (count.Width / 2), p.Y - (count.Height / 2)));
            }
        }

        // Labels never overlap: the selected, hovered and busiest places win.
        var labelAll = all.Count <= 25 || Zoom > 20;
        var taken = new List<Rect>();
        foreach (var (m, p) in visible.OrderByDescending(v => v.Marker.Id == SelectedId || v.Marker.Id == _hover).ThenByDescending(v => v.Marker.Count))
        {
            var important = m.Id == SelectedId || m.Id == _hover;
            if (!labelAll && !important)
            {
                continue;
            }

            var text = new FormattedText(m.Label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(LabelFont, FontStyle.Normal, FontWeight.SemiBold), 12, TextBrush);
            var r = MarkerRadius(m);
            var box = new Rect(p.X - (text.Width / 2) - 6, p.Y + r + 6, text.Width + 12, text.Height + 4);
            if (!important && taken.Any(t => t.Intersects(box)))
            {
                continue;
            }

            taken.Add(box);
            context.FillRectangle(new SolidColorBrush(Color.FromArgb(210, 8, 11, 16)), box);
            context.DrawText(text, new Point(box.X + 6, box.Y + 2));
        }
    }

    private void DrawCursorPosition(DrawingContext context, Rect bounds)
    {
        if (_pointer is not { } pointer)
        {
            return;
        }

        var (lat, lon) = Unproject(ToMap(pointer));
        var label = string.Create(CultureInfo.InvariantCulture, $"{Math.Abs(lat):0.000}° {(lat >= 0 ? 'N' : 'S')}   {Math.Abs(lon):0.000}° {(lon >= 0 ? 'E' : 'W')}");
        var text = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(MonoFont), 11, MutedBrush);
        context.FillRectangle(new SolidColorBrush(Color.FromArgb(200, 8, 11, 16)), new Rect(10, bounds.Height - text.Height - 14, text.Width + 16, text.Height + 8));
        context.DrawText(text, new Point(18, bounds.Height - text.Height - 10));
    }
}

/// <summary>Country outlines, lakes and labels decoded from the embedded Natural Earth extract.</summary>
internal sealed class WorldMapData
{
    private WorldMapData(Geometry land, Geometry lakes, IReadOnlyList<MapLabel> countries, IReadOnlyList<MapLabel> places)
    {
        Land = land;
        Lakes = lakes;
        Countries = countries;
        Places = places;
    }

    public Geometry Land { get; }

    public Geometry Lakes { get; }

    public IReadOnlyList<MapLabel> Countries { get; }

    public IReadOnlyList<MapLabel> Places { get; }

    public static WorldMapData Load()
    {
        using var resource = typeof(WorldMapData).Assembly.GetManifestResourceStream("world.bin.gz")
                             ?? throw new InvalidOperationException("Map data is missing from the build.");
        using var gzip = new GZipStream(resource, CompressionMode.Decompress);
        using var reader = new BinaryReader(gzip, Encoding.UTF8);
        if (Encoding.ASCII.GetString(reader.ReadBytes(4)) != "BOWM" || reader.ReadUInt16() != 1)
        {
            throw new InvalidDataException("Unknown map data format.");
        }

        var land = ReadRings(reader);
        var lakes = ReadRings(reader);
        var countries = ReadLabels(reader);
        var places = ReadLabels(reader);
        return new WorldMapData(land, lakes, countries, places);
    }

    private static StreamGeometry ReadRings(BinaryReader reader)
    {
        var geometry = new StreamGeometry();
        using var ctx = geometry.Open();
        ctx.SetFillRule(FillRule.EvenOdd);
        var count = reader.ReadUInt32();
        for (var r = 0; r < count; r++)
        {
            var points = reader.ReadUInt32();
            for (var i = 0; i < points; i++)
            {
                var lon = reader.ReadInt16() / 100.0;
                var lat = reader.ReadInt16() / 100.0;
                var p = WorldMap.Project(lat, lon);
                if (i == 0)
                {
                    ctx.BeginFigure(p, true);
                }
                else
                {
                    ctx.LineTo(p);
                }
            }

            ctx.EndFigure(true);
        }

        return geometry;
    }

    private static List<MapLabel> ReadLabels(BinaryReader reader)
    {
        var count = reader.ReadUInt32();
        var labels = new List<MapLabel>((int)count);
        for (var i = 0; i < count; i++)
        {
            var name = Encoding.UTF8.GetString(reader.ReadBytes(reader.ReadByte()));
            var lon = reader.ReadInt16() / 100.0;
            var lat = reader.ReadInt16() / 100.0;
            labels.Add(new MapLabel(name, lat, lon, reader.ReadByte()));
        }

        return labels;
    }
}

internal sealed record MapLabel(string Name, double Latitude, double Longitude, int Rank);
