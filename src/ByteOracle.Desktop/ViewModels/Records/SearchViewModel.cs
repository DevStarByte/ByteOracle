using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Threading;
using ByteOracle.Application.Search;
using ByteOracle.Desktop.Localization;
using ByteOracle.Desktop.Services;
using ByteOracle.Domain.Objects;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ByteOracle.Desktop.ViewModels.Records;

public sealed record SearchRow(SearchHit Hit)
{
    private static readonly IBrush Signal = new SolidColorBrush(Color.Parse("#00E5FF"));

    public string Icon => Hit.Kind == ObjectKind.Dossier ? "folder-open" : Hit.TypeIcon ?? "user";

    public IBrush IconBrush => Hit.TypeColor is { } c ? new SolidColorBrush(Color.Parse(c)) : Signal;

    public string KindLabel => Hit.Kind == ObjectKind.Dossier
        ? Loc.Get("Search.KindDossier")
        : RecordLabels.EntityType(Hit.TypeKey ?? string.Empty, Loc.Get("Search.KindEntity"));

    public string Updated => RecordLabels.Relative(Hit.UpdatedAtUtc);
}

public sealed record ScopeChoice(SearchScope Scope, string Label);

public sealed partial class SearchViewModel : PageViewModel
{
    private readonly ISearchService _search;
    private readonly RecordNavigator _navigator;
    private readonly DispatcherTimer _debounce;
    private int _generation;
    private bool _quiet;

    [ObservableProperty]
    private string _query = string.Empty;

    [ObservableProperty]
    private ScopeChoice? _scope;

    [ObservableProperty]
    private bool _includeArchived;

    [ObservableProperty]
    private bool _isSearching;

    public SearchViewModel(ISearchService search, RecordNavigator navigator)
    {
        _search = search;
        _navigator = navigator;
        _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        _debounce.Tick += async (_, _) =>
        {
            _debounce.Stop();
            await RunAsync();
        };
        Scopes = BuildScopes();
        _quiet = true;
        Scope = Scopes[0];
        _quiet = false;
    }

    public ObservableCollection<SearchRow> Results { get; } = [];

    public IReadOnlyList<ScopeChoice> Scopes { get; private set; }

    public bool HasQuery => !string.IsNullOrWhiteSpace(Query);

    public bool NoResults => HasQuery && !IsSearching && Results.Count == 0;

    public string ResultCountLabel => Loc.Format(Results.Count == 1 ? "Search.ResultOne" : "Search.Results", Results.Count);

    public override Task ActivateAsync()
    {
        var scope = Scope?.Scope ?? SearchScope.All;
        Scopes = BuildScopes();
        OnPropertyChanged(nameof(Scopes));
        _quiet = true;
        Scope = Scopes.First(s => s.Scope == scope);
        _quiet = false;
        return RunAsync();
    }

    partial void OnQueryChanged(string value)
    {
        OnPropertyChanged(nameof(HasQuery));
        _debounce.Stop();
        _debounce.Start();
    }

    partial void OnScopeChanged(ScopeChoice? value)
    {
        if (!_quiet)
        {
            _ = RunAsync();
        }
    }

    partial void OnIncludeArchivedChanged(bool value) => _ = RunAsync();

    [RelayCommand]
    private Task OpenAsync(SearchRow? row) => row is null ? Task.CompletedTask : _navigator.OpenAsync(row.Hit.Kind, row.Hit.Id);

    private async Task RunAsync()
    {
        var generation = ++_generation;
        if (!HasQuery)
        {
            Results.Clear();
            Notify();
            return;
        }

        IsSearching = true;
        try
        {
            var hits = await _search.SearchAsync(Query, Scope?.Scope ?? SearchScope.All, 100, IncludeArchived);
            if (generation != _generation)
            {
                return; // a newer query has started
            }

            Results.Clear();
            foreach (var hit in hits)
            {
                Results.Add(new SearchRow(hit));
            }
        }
        finally
        {
            if (generation == _generation)
            {
                IsSearching = false;
                Notify();
            }
        }
    }

    private void Notify()
    {
        OnPropertyChanged(nameof(NoResults));
        OnPropertyChanged(nameof(ResultCountLabel));
    }

    private static List<ScopeChoice> BuildScopes() =>
    [
        new(SearchScope.All, Loc.Get("Search.ScopeAll")),
        new(SearchScope.Dossiers, Loc.Get("Nav.Dossiers")),
        new(SearchScope.Entities, Loc.Get("Nav.Entities")),
    ];
}
