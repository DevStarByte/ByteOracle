using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Threading;
using ByteOracle.Application.Relationships;
using ByteOracle.Application.Search;
using ByteOracle.Desktop.Controls;
using ByteOracle.Desktop.Localization;
using ByteOracle.Desktop.Services;
using ByteOracle.Domain.Objects;
using ByteOracle.Graph;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ByteOracle.Desktop.ViewModels.Records;

/// <summary>A relationship type filter toggle.</summary>
public sealed partial class TypeToggle(RelationshipTypeInfo type) : ObservableObject
{
    public RelationshipTypeInfo Type { get; } = type;

    public string Label => RecordLabels.Relationship(Type);

    public IBrush Brush { get; } = new SolidColorBrush(Color.Parse(type.Color));

    [ObservableProperty]
    private bool _isOn = true;
}

public sealed record DepthChoice(int Depth, string Label);

public sealed record ModeChoice(bool WholeVault, string Label);

/// <summary>A quick filter that turns on one group of relationship types (null keys: all of them).</summary>
public sealed record FilterPreset(string Name, string Label, IReadOnlySet<string>? Keys);

/// <summary>Network page: neighbourhood or whole-vault graph, filters, path finding, selection details.</summary>
public sealed partial class NetworkViewModel : PageViewModel
{
    private static readonly Color DossierColor = Color.Parse("#00E5FF");

    private readonly IRelationshipService _relationships;
    private readonly ISearchService _search;
    private readonly RecordNavigator _navigator;
    private readonly DispatcherTimer _centerDebounce;
    private readonly DispatcherTimer _pathDebounce;
    private readonly Dictionary<Guid, RecordRef> _records = [];
    private readonly Dictionary<Guid, GraphEdge> _edges = [];
    private readonly Dictionary<Guid, Avalonia.Media.Imaging.Bitmap?> _portraits = [];
    private readonly MediaCache _media;
    private bool _quiet;
    private bool _applyingPreset;

    [ObservableProperty]
    private ModeChoice? _mode;

    [ObservableProperty]
    private DepthChoice? _depth;

    [ObservableProperty]
    private RecordRef? _center;

    [ObservableProperty]
    private string _centerQuery = string.Empty;

    [ObservableProperty]
    private bool _showMentions = true;

    [ObservableProperty]
    private bool _includeArchived;

    [ObservableProperty]
    private IReadOnlyList<GraphNodeModel> _nodes = [];

    [ObservableProperty]
    private IReadOnlyList<GraphEdgeModel> _graphEdges = [];

    [ObservableProperty]
    private Guid? _selectedId;

    [ObservableProperty]
    private IReadOnlyList<Guid> _pathEdges = [];

    [ObservableProperty]
    private string _pathQuery = string.Empty;

    [ObservableProperty]
    private string? _pathMessage;

    [ObservableProperty]
    private bool _truncated;

    [ObservableProperty]
    private bool _isLoading;

    public NetworkViewModel(IRelationshipService relationships, ISearchService search, RecordNavigator navigator, MediaCache media)
    {
        _media = media;
        _relationships = relationships;
        _search = search;
        _navigator = navigator;
        _centerDebounce = Services.Debounce.Create(170, () => SearchAsync(CenterQuery, CenterCandidates));
        _pathDebounce = Services.Debounce.Create(170, () => SearchAsync(PathQuery, PathCandidates));
        BuildChoices();
    }

    public List<ModeChoice> Modes { get; private set; } = [];

    public List<DepthChoice> Depths { get; private set; } = [];

    public ObservableCollection<TypeToggle> TypeFilters { get; } = [];

    public IReadOnlyList<FilterPreset> Presets { get; } =
    [
        new("all", Loc.Get("Network.Preset.All"), null),
        new("family", Loc.Get("Network.Preset.Family"), RelationshipKeys.Family),
        new("personal", Loc.Get("Network.Preset.Personal"), RelationshipKeys.Personal),
        new("work", Loc.Get("Network.Preset.Work"), RelationshipKeys.Work),
    ];

    public ObservableCollection<LinkCandidate> CenterCandidates { get; } = [];

    public ObservableCollection<LinkCandidate> PathCandidates { get; } = [];

    public bool IsNeighbourhood => Mode?.WholeVault == false;

    public bool IsEmpty => Nodes.Count == 0 && !IsLoading;

    public bool HasNoLinks => Nodes.Count > 0 && GraphEdges.Count == 0;

    public string Summary => Loc.Format("Network.Summary", Nodes.Count, GraphEdges.Count);

    public RecordRef? Selected => SelectedId is { } id ? _records.GetValueOrDefault(id) : null;

    public string SelectedKind => Selected is null ? string.Empty
        : Selected.Kind == ObjectKind.Dossier ? Loc.Get("Search.KindDossier") : RecordLabels.EntityType(Selected.TypeKey ?? string.Empty, Loc.Get("Search.KindEntity"));

    public int SelectedDegree => SelectedId is { } id ? _edges.Values.Count(e => e.SourceId == id || e.TargetId == id) : 0;

    public string SelectedDegreeLabel => Loc.Format("Network.Degree", SelectedDegree);

    public bool HasSelection => Selected is not null;

    public bool HasPath => PathEdges.Count > 0;

    public override async Task ActivateAsync()
    {
        BuildChoices();
        await RefreshTypeFiltersAsync();
        await LoadAsync();
    }

    /// <summary>Turns on exactly the types of a preset (all types for "All") and reloads once.</summary>
    [RelayCommand]
    private async Task ApplyPresetAsync(FilterPreset preset)
    {
        _applyingPreset = true;
        try
        {
            foreach (var toggle in TypeFilters)
            {
                toggle.IsOn = preset.Keys is null || preset.Keys.Contains(toggle.Type.Key);
            }
        }
        finally
        {
            _applyingPreset = false;
        }

        await LoadAsync();
    }

    /// <summary>
    /// Builds the type toggles, or brings them up to date after types were added, renamed or deleted on
    /// the Types page. Existing toggles keep their on/off state; new types start on.
    /// </summary>
    private async Task RefreshTypeFiltersAsync()
    {
        var types = (await _relationships.ListTypesAsync())
            .OrderBy(t => RecordLabels.Relationship(t), StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        // Link counts change all the time; only a changed set of types needs new toggles.
        if (types.Select(t => t with { LinkCount = 0 }).SequenceEqual(TypeFilters.Select(f => f.Type with { LinkCount = 0 })))
        {
            return;
        }

        var wasOn = TypeFilters.ToDictionary(f => f.Type.Id, f => f.IsOn);
        TypeFilters.Clear();
        foreach (var type in types)
        {
            var toggle = new TypeToggle(type) { IsOn = wasOn.GetValueOrDefault(type.Id, true) };
            toggle.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(TypeToggle.IsOn) && !_applyingPreset)
                {
                    _ = LoadAsync();
                }
            };
            TypeFilters.Add(toggle);
        }
    }

    /// <summary>Centres the graph on a record (from "show in network").</summary>
    public async Task ShowAsync(Guid id)
    {
        if (TypeFilters.Count == 0)
        {
            await ActivateAsync();
        }

        var graph = await _relationships.GetGraphAsync(new GraphQuery(id, Depth: 1, IncludeArchived: true, MaxNodes: 1));
        _quiet = true;
        Center = graph.Nodes.FirstOrDefault(n => n.Id == id);
        CenterQuery = Center?.Title ?? string.Empty;
        Mode = Modes.First(m => !m.WholeVault);
        _quiet = false;
        CenterCandidates.Clear();
        await LoadAsync();
        SelectedId = id;
    }

    partial void OnModeChanged(ModeChoice? value)
    {
        OnPropertyChanged(nameof(IsNeighbourhood));
        if (!_quiet)
        {
            _ = LoadAsync();
        }
    }

    partial void OnDepthChanged(DepthChoice? value)
    {
        if (!_quiet && IsNeighbourhood)
        {
            _ = LoadAsync();
        }
    }

    partial void OnShowMentionsChanged(bool value) => _ = LoadAsync();

    partial void OnIncludeArchivedChanged(bool value) => _ = LoadAsync();

    partial void OnCenterQueryChanged(string value)
    {
        if (_quiet || value == Center?.Title)
        {
            return;
        }

        _centerDebounce.Stop();
        _centerDebounce.Start();
    }

    partial void OnPathQueryChanged(string value)
    {
        _pathDebounce.Stop();
        _pathDebounce.Start();
    }

    partial void OnSelectedIdChanged(Guid? value)
    {
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(SelectedKind));
        OnPropertyChanged(nameof(SelectedDegreeLabel));
        OnPropertyChanged(nameof(HasSelection));
    }

    partial void OnPathEdgesChanged(IReadOnlyList<Guid> value) => OnPropertyChanged(nameof(HasPath));

    [RelayCommand]
    private async Task ChooseCenterAsync(LinkCandidate candidate)
    {
        await ShowAsync(candidate.Hit.Id);
    }

    [RelayCommand]
    private async Task CenterOnSelectedAsync()
    {
        if (SelectedId is { } id)
        {
            await ShowAsync(id);
        }
    }

    /// <summary>Adds the selected (or given) node's direct neighbours to the current graph.</summary>
    [RelayCommand]
    private async Task ExpandAsync(Guid? id)
    {
        var target = id ?? SelectedId;
        if (target is null)
        {
            return;
        }

        var graph = await _relationships.GetGraphAsync(Query(target, 1));
        Merge(graph);
        SelectedId = target;
    }

    [RelayCommand]
    private Task OpenSelectedAsync() =>
        Selected is { } r ? _navigator.OpenAsync(r.Kind, r.Id) : Task.CompletedTask;

    [RelayCommand]
    private async Task FindPathAsync(LinkCandidate target)
    {
        PathCandidates.Clear();
        PathQuery = target.Hit.Title;
        var from = SelectedId ?? Center?.Id;
        if (from is null)
        {
            PathMessage = Loc.Get("Network.PathNeedsStart");
            return;
        }

        var path = await _relationships.FindPathAsync(from.Value, target.Hit.Id);
        if (path is null)
        {
            PathEdges = [];
            PathMessage = Loc.Get("Network.NoPath");
            return;
        }

        Merge(path);
        PathEdges = path.Edges.Select(e => e.Id).ToList();
        PathMessage = Loc.Format("Network.PathFound", path.Edges.Count);
    }

    [RelayCommand]
    private void ClearPath()
    {
        PathEdges = [];
        PathMessage = null;
        PathQuery = string.Empty;
        PathCandidates.Clear();
    }

    private GraphQuery Query(Guid? center, int depth) => new(
        center,
        depth,
        TypeFilters.All(t => t.IsOn) ? null : TypeFilters.Where(t => t.IsOn).Select(t => t.Type.Id).ToHashSet(),
        ShowMentions,
        IncludeArchived);

    private async Task LoadAsync()
    {
        if (Mode is null)
        {
            return;
        }

        IsLoading = true;
        try
        {
            var whole = Mode.WholeVault || Center is null;
            var graph = await _relationships.GetGraphAsync(Query(whole ? null : Center!.Id, Depth?.Depth ?? 2));
            _records.Clear();
            _edges.Clear();
            Truncated = graph.Truncated;
            PathEdges = [];
            PathMessage = null;
            Merge(graph);
            if (SelectedId is { } s && !_records.ContainsKey(s))
            {
                SelectedId = null;
            }
        }
        finally
        {
            IsLoading = false;
            OnPropertyChanged(nameof(IsEmpty));
        }
    }

    private void Merge(GraphData graph)
    {
        foreach (var node in graph.Nodes)
        {
            _records[node.Id] = node;
        }

        foreach (var edge in graph.Edges)
        {
            _edges[edge.Id] = edge;
        }

        Nodes = _records.Values.Select(ToNode).ToList();
        _ = LoadPortraitsAsync();
        GraphEdges = _edges.Values.Select(ToEdge).ToList();
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(HasNoLinks));
        OnPropertyChanged(nameof(SelectedDegreeLabel));
    }

    /// <summary>Loads profile photos for entity nodes that have one, then redraws once.</summary>
    private async Task LoadPortraitsAsync()
    {
        var missing = _records.Values
            .Where(r => r.ProfileImageId is { } id && !_portraits.ContainsKey(id))
            .Select(r => r.ProfileImageId!.Value)
            .Distinct()
            .ToList();
        if (missing.Count == 0)
        {
            return;
        }

        foreach (var id in missing)
        {
            _portraits[id] = await _media.GetThumbnailAsync(id);
        }

        Nodes = _records.Values.Select(ToNode).ToList();
    }

    private GraphNodeModel ToNode(RecordRef r) => r.Kind switch
    {
        ObjectKind.Dossier => new GraphNodeModel(r.Id, r.Title, r.RefCode, GraphNodeShape.Chamfered, DossierColor, Icon.GlyphFor("folder-open"), r.IsArchived),
        ObjectKind.File => new GraphNodeModel(r.Id, r.Title, r.RefCode, GraphNodeShape.Chamfered, Color.Parse("#8A9AAB"), Icon.GlyphFor("file-text"), r.IsArchived),
        _ => new GraphNodeModel(r.Id, r.Title, r.RefCode, GraphNodeShape.Circle, Color.Parse(r.TypeColor ?? "#8A9AAB"), Icon.GlyphFor(r.TypeIcon ?? "user"), r.IsArchived,
            r.ProfileImageId is { } photo ? _portraits.GetValueOrDefault(photo) : null),
    };

    private static GraphEdgeModel ToEdge(GraphEdge e) =>
        new(e.Id, e.SourceId, e.TargetId, RecordLabels.Relationship(e.Type), Color.Parse(e.Type.Color), e.Confidence, e.Type.IsDirected, e.Type.IsAutomatic);

    private async Task SearchAsync(string query, ObservableCollection<LinkCandidate> target)
    {
        target.Clear();
        if (query.Trim().Length < 1)
        {
            return;
        }

        foreach (var hit in await _search.SearchAsync(query, SearchScope.All, 6, IncludeArchived))
        {
            target.Add(new LinkCandidate(hit));
        }
    }

    private void BuildChoices()
    {
        var whole = Mode?.WholeVault ?? true;
        var depth = Depth?.Depth ?? 2;
        Modes = [new ModeChoice(true, Loc.Get("Network.WholeVault")), new ModeChoice(false, Loc.Get("Network.Neighbourhood"))];
        Depths = [new DepthChoice(1, "1"), new DepthChoice(2, "2"), new DepthChoice(3, "3")];
        OnPropertyChanged(nameof(Modes));
        OnPropertyChanged(nameof(Depths));
        _quiet = true;
        Mode = Modes.First(m => m.WholeVault == whole);
        Depth = Depths.First(d => d.Depth == depth);
        _quiet = false;
    }
}
