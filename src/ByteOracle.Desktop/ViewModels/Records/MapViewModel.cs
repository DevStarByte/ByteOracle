using System.Collections.ObjectModel;
using Avalonia.Media;
using ByteOracle.Application.Records;
using ByteOracle.Application.Relationships;
using ByteOracle.Desktop.Localization;
using ByteOracle.Desktop.Services;
using ByteOracle.Domain.Objects;
using ByteOracle.Graph;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ByteOracle.Desktop.ViewModels.Records;

/// <summary>A location record, with its position (if known) and the records connected to it.</summary>
public sealed class MapPlace(EntityListItem item, GeoPoint? point, IReadOnlyList<LinkedRecord> connected)
{
    public EntityListItem Item { get; } = item;

    public Guid Id => Item.Id;

    public string Title => Item.Title;

    public GeoPoint? Point { get; } = point;

    public bool IsPlaced => Point is not null;

    public string PositionLabel => Point?.ToString() ?? Loc.Get("Map.NoPosition");

    public IReadOnlyList<LinkedRecord> Connected { get; } = connected;

    public bool HasConnected => Connected.Count > 0;

    public string ConnectedLabel => Loc.Format("Map.Connected", Connected.Count);

    public IBrush Brush => new SolidColorBrush(Color.Parse(Item.Type.Color));
}

/// <summary>
/// Map page: location records with coordinates on an offline world map, sized by how many records connect to
/// them; selecting one lists those records and draws lines to other places they are connected to.
/// Locations without coordinates can be placed by clicking on the map.
/// </summary>
public sealed partial class MapViewModel(IEntityService entities, IRelationshipService relationships, RecordNavigator navigator, INotifier notifier) : PageViewModel
{
    private List<MapPlace> _places = [];

    [ObservableProperty]
    private IReadOnlyList<MapMarker> _markers = [];

    [ObservableProperty]
    private IReadOnlyList<MapLink> _links = [];

    [ObservableProperty]
    private Guid? _selectedId;

    [ObservableProperty]
    private MapPlace? _selected;

    [ObservableProperty]
    private MapPlace? _placing;

    public ObservableCollection<MapPlace> Unplaced { get; } = [];

    public bool HasUnplaced => Unplaced.Count > 0;

    public bool IsPlacing => Placing is not null;

    public bool HasSelection => Selected is not null;

    public string PlacingLabel => Placing is { } p ? Loc.Format("Map.PlacingHint", p.Title) : string.Empty;

    public string Summary => Loc.Format("Map.Summary", Markers.Count, Unplaced.Count);

    public bool IsEmpty => _places.Count == 0;

    public override Task ActivateAsync() => ReloadAsync();

    /// <summary>Called by the map when empty ground is clicked; places the location being placed there.</summary>
    public async Task MapClickedAsync(double latitude, double longitude)
    {
        if (Placing is not { } place)
        {
            SelectedId = null;
            return;
        }

        var point = new GeoPoint(Math.Round(latitude, 4), Math.Round(longitude, 4));
        await entities.SetFieldAsync(place.Id, FieldCatalog.Coordinates, [new FieldValue(point.ToString())]);
        notifier.Success(Loc.Get("Map.Placed"), place.Title);
        Placing = null;
        await ReloadAsync();
        SelectedId = place.Id;
    }

    public Task OpenAsync(Guid id) => navigator.OpenAsync(ObjectKind.Entity, id);

    partial void OnSelectedIdChanged(Guid? value)
    {
        Selected = _places.FirstOrDefault(p => p.Id == value);
        Links = Selected is { } s ? LinksFrom(s) : [];
    }

    partial void OnSelectedChanged(MapPlace? value) => OnPropertyChanged(nameof(HasSelection));

    partial void OnPlacingChanged(MapPlace? value)
    {
        OnPropertyChanged(nameof(IsPlacing));
        OnPropertyChanged(nameof(PlacingLabel));
    }

    partial void OnMarkersChanged(IReadOnlyList<MapMarker> value) => OnPropertyChanged(nameof(Summary));

    [RelayCommand]
    private void StartPlacing(MapPlace place) => Placing = place;

    [RelayCommand]
    private void MoveSelected()
    {
        if (Selected is { } s)
        {
            Placing = s;
        }
    }

    [RelayCommand]
    private void CancelPlacing() => Placing = null;

    [RelayCommand]
    private Task OpenSelectedAsync() => Selected is { } s ? OpenAsync(s.Id) : Task.CompletedTask;

    [RelayCommand]
    private Task OpenRecordAsync(LinkedRecord record) => navigator.OpenAsync(record.Ref.Kind, record.Ref.Id);

    /// <summary>Dashed lines to other places that share a connected record with this one.</summary>
    private List<MapLink> LinksFrom(MapPlace place)
    {
        var mine = place.Connected.Select(c => c.Ref.Id).ToHashSet();
        return [.. _places
            .Where(p => p.Id != place.Id && p.IsPlaced && p.Connected.Any(c => mine.Contains(c.Ref.Id)))
            .Select(p => new MapLink(place.Id, p.Id, Color.Parse("#00E5FF")))];
    }

    private async Task ReloadAsync()
    {
        var types = await entities.ListTypesAsync();
        var places = new List<MapPlace>();
        foreach (var type in types.Where(t => t.Sections.SelectMany(s => s.Fields).Any(f => f.Key == FieldCatalog.Coordinates)))
        {
            foreach (var item in await entities.ListAsync(new EntityQuery(EntityTypeId: type.Id)))
            {
                var detail = await entities.GetAsync(item.Id);
                GeoPoint? point = detail?.FieldValues.GetValueOrDefault(FieldCatalog.Coordinates) is [{ } value, ..] && GeoPoint.TryParse(value.Text, out var p) ? p : null;
                var connected = (await relationships.ListForAsync(item.Id))
                    .Where(l => !l.Type.IsAttachment)
                    .Select(l => l.Other)
                    .DistinctBy(r => r.Id)
                    .OrderBy(r => r.Title, StringComparer.CurrentCulture)
                    .Select(r => new LinkedRecord(r))
                    .ToList();
                places.Add(new MapPlace(item, point, connected));
            }
        }

        _places = places;
        Unplaced.Clear();
        foreach (var place in places.Where(p => !p.IsPlaced))
        {
            Unplaced.Add(place);
        }

        Markers = [.. places.Where(p => p.IsPlaced).Select(p => new MapMarker(p.Id, p.Point!.Value.Latitude, p.Point.Value.Longitude, p.Title, Color.Parse(p.Item.Type.Color), p.Connected.Count))];
        OnSelectedIdChanged(SelectedId);
        OnPropertyChanged(nameof(HasUnplaced));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(IsEmpty));
    }
}
