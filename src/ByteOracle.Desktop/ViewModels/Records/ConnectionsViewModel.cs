using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using Avalonia.Threading;
using ByteOracle.Application.Records;
using ByteOracle.Application.Relationships;
using ByteOracle.Application.Search;
using ByteOracle.Desktop.Localization;
using ByteOracle.Desktop.Services;
using ByteOracle.Domain.Objects;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ByteOracle.Desktop.ViewModels.Records;

/// <summary>One link as seen from the open record.</summary>
public sealed record ConnectionRow(RelationshipView View)
{
    private static readonly IBrush Signal = new SolidColorBrush(Color.Parse("#00E5FF"));

    public string Verb => View.Outgoing ? View.Type.Label : View.Type.InverseLabel;

    public string Icon => View.Other.Kind switch
    {
        ObjectKind.Dossier => "folder-open",
        ObjectKind.File => "file-text",
        _ => View.Other.TypeIcon ?? "user",
    };

    public IBrush IconBrush => View.Other.TypeColor is { } c ? new SolidColorBrush(Color.Parse(c)) : Signal;

    public bool IsAutomatic => View.Type.IsAutomatic;

    public bool CanEdit => !IsAutomatic;

    /// <summary>0–1 for the confidence bar.</summary>
    public double ConfidenceFraction => View.Confidence / 100.0;

    public string ConfidenceLabel => View.Confidence.ToString(CultureInfo.InvariantCulture) + "%";

    public bool HasNote => View.Note.Length > 0;

    public bool HasDates => View.ValidFrom is not null || View.ValidTo is not null;

    public string Dates => $"{View.ValidFrom?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "…"} – {View.ValidTo?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "…"}";
}

/// <summary>Links grouped by how they read from the open record ("works for", "owns", …).</summary>
public sealed record ConnectionGroup(string Verb, IReadOnlyList<ConnectionRow> Rows);

/// <summary>A phrasing of a relationship type from the open record's point of view.</summary>
public sealed record LinkPhrase(RelationshipTypeInfo Type, bool Outgoing)
{
    public string Label => Outgoing || !Type.IsDirected ? Type.Label : Type.InverseLabel;

    public IBrush Brush => new SolidColorBrush(Color.Parse(Type.Color));
}

public sealed record LinkCandidate(SearchHit Hit)
{
    private static readonly IBrush Signal = new SolidColorBrush(Color.Parse("#00E5FF"));

    public string Icon => Hit.Kind switch
    {
        ObjectKind.Dossier => "folder-open",
        ObjectKind.File => "file-text",
        _ => Hit.TypeIcon ?? "user",
    };

    public IBrush IconBrush => Hit.TypeColor is { } c ? new SolidColorBrush(Color.Parse(c)) : Signal;
}

/// <summary>Connections panel of a dossier or entity: list, add, edit and remove links.</summary>
public sealed partial class ConnectionsViewModel : ViewModelBase
{
    private readonly Guid _recordId;
    private readonly IRelationshipService _relationships;
    private readonly ISearchService _search;
    private readonly RecordNavigator _navigator;
    private readonly INotifier _notifier;
    private readonly DispatcherTimer _searchDebounce;
    private int _searchGeneration;

    [ObservableProperty]
    private bool _isEditing;

    [ObservableProperty]
    private ConnectionRow? _editingRow;

    [ObservableProperty]
    private string _targetQuery = string.Empty;

    [ObservableProperty]
    private LinkCandidate? _target;

    [ObservableProperty]
    private LinkPhrase? _phrase;

    [ObservableProperty]
    private double _confidence = 50;

    [ObservableProperty]
    private string _note = string.Empty;

    [ObservableProperty]
    private DateTime? _validFrom;

    [ObservableProperty]
    private DateTime? _validTo;

    [ObservableProperty]
    private string? _formError;

    [ObservableProperty]
    private int _count;

    public ConnectionsViewModel(Guid recordId, IRelationshipService relationships, ISearchService search, RecordNavigator navigator, INotifier notifier)
    {
        _recordId = recordId;
        _relationships = relationships;
        _search = search;
        _navigator = navigator;
        _notifier = notifier;
        _searchDebounce = Debounce.Create(160, () => SearchTargetsAsync());
    }

    public ObservableCollection<ConnectionGroup> Groups { get; } = [];

    public ObservableCollection<LinkCandidate> Candidates { get; } = [];

    public List<LinkPhrase> Phrases { get; private set; } = [];

    public bool IsEmpty => Count == 0;

    public bool IsNew => EditingRow is null;

    public string ConfidenceLabel => Math.Round(Confidence).ToString(CultureInfo.InvariantCulture) + "%";

    public async Task LoadAsync()
    {
        var types = await _relationships.ListTypesAsync();
        Phrases = types
            .Where(t => !t.IsManaged)
            .SelectMany(t => t.IsDirected ? new[] { new LinkPhrase(t, true), new LinkPhrase(t, false) } : [new LinkPhrase(t, true)])
            .OrderBy(p => p.Label, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        OnPropertyChanged(nameof(Phrases));
        await ReloadAsync();
    }

    public async Task ReloadAsync()
    {
        var views = (await _relationships.ListForAsync(_recordId)).Where(v => !v.Type.IsAttachment).ToList();
        Groups.Clear();
        foreach (var group in views.Select(v => new ConnectionRow(v))
                     .GroupBy(r => (r.Verb, r.IsAutomatic))
                     .OrderBy(g => g.Key.IsAutomatic)
                     .ThenBy(g => g.Key.Verb, StringComparer.CurrentCultureIgnoreCase))
        {
            Groups.Add(new ConnectionGroup(group.Key.Verb, group.ToList()));
        }

        Count = views.Count;
        OnPropertyChanged(nameof(IsEmpty));
    }

    partial void OnTargetQueryChanged(string value)
    {
        if (Target is not null && value == Target.Hit.Title)
        {
            return;
        }

        Target = null;
        _searchDebounce.Stop();
        _searchDebounce.Start();
    }

    partial void OnConfidenceChanged(double value) => OnPropertyChanged(nameof(ConfidenceLabel));

    partial void OnEditingRowChanged(ConnectionRow? value) => OnPropertyChanged(nameof(IsNew));

    [RelayCommand]
    private void BeginAdd()
    {
        EditingRow = null;
        Target = null;
        TargetQuery = string.Empty;
        Candidates.Clear();
        Phrase = Phrases.FirstOrDefault(p => p.Type.Key == "associated") ?? Phrases.FirstOrDefault();
        Confidence = 50;
        Note = string.Empty;
        ValidFrom = ValidTo = null;
        FormError = null;
        IsEditing = true;
    }

    [RelayCommand]
    private void BeginEdit(ConnectionRow row)
    {
        if (!row.CanEdit)
        {
            return;
        }

        EditingRow = row;
        Candidates.Clear();
        TargetQuery = row.View.Other.Title;
        Phrase = Phrases.FirstOrDefault(p => p.Type.Id == row.View.Type.Id && (p.Outgoing == row.View.Outgoing || !p.Type.IsDirected));
        Confidence = row.View.Confidence;
        Note = row.View.Note;
        ValidFrom = row.View.ValidFrom?.ToDateTime(TimeOnly.MinValue);
        ValidTo = row.View.ValidTo?.ToDateTime(TimeOnly.MinValue);
        FormError = null;
        IsEditing = true;
    }

    [RelayCommand]
    private void CancelEdit()
    {
        IsEditing = false;
        EditingRow = null;
    }

    [RelayCommand]
    private void ChooseTarget(LinkCandidate candidate)
    {
        Target = candidate;
        TargetQuery = candidate.Hit.Title;
        Candidates.Clear();
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        FormError = null;
        if (Phrase is null)
        {
            FormError = Loc.Get("Links.ChooseType");
            return;
        }

        try
        {
            if (EditingRow is { } row)
            {
                // Endpoints stay as they are; direction follows the existing link.
                var source = row.View.Outgoing ? _recordId : row.View.Other.Id;
                var target = row.View.Outgoing ? row.View.Other.Id : _recordId;
                await _relationships.UpdateAsync(row.View.Id, Input(source, target));
            }
            else
            {
                if (Target is null)
                {
                    FormError = Loc.Get("Links.ChooseTarget");
                    return;
                }

                var outgoing = Phrase.Outgoing || !Phrase.Type.IsDirected;
                await _relationships.CreateAsync(Input(outgoing ? _recordId : Target.Hit.Id, outgoing ? Target.Hit.Id : _recordId));
                _notifier.Success(Loc.Get("Links.Added"), $"{Phrase.Label} {Target.Hit.Title}");
            }

            IsEditing = false;
            EditingRow = null;
            await ReloadAsync();
        }
        catch (RecordValidationException ex)
        {
            FormError = ex.Field switch
            {
                "duplicate" => Loc.Get("Links.Duplicate"),
                "dates" => Loc.Get("Links.BadDates"),
                "target" => Loc.Get("Links.BadTarget"),
                _ => ex.Message,
            };
        }
    }

    [RelayCommand]
    private async Task RemoveAsync(ConnectionRow row)
    {
        if (!row.CanEdit)
        {
            return;
        }

        await _relationships.DeleteAsync(row.View.Id);
        _notifier.Info(Loc.Get("Links.Removed"), $"{row.Verb} {row.View.Other.Title}");
        await ReloadAsync();
    }

    [RelayCommand]
    private Task OpenAsync(ConnectionRow row) => _navigator.OpenAsync(row.View.Other.Kind, row.View.Other.Id);

    [RelayCommand]
    private Task ShowInNetworkAsync() => _navigator.ShowInNetworkAsync(_recordId);

    [RelayCommand]
    private Task ShowInTimelineAsync() => _navigator.ShowInTimelineAsync(_recordId);

    private RelationshipInput Input(Guid source, Guid target) => new(
        source, target, Phrase!.Type.Id, Note, (int)Math.Round(Confidence),
        ValidFrom is { } from ? DateOnly.FromDateTime(from) : null,
        ValidTo is { } to ? DateOnly.FromDateTime(to) : null);

    private async Task SearchTargetsAsync()
    {
        var generation = ++_searchGeneration;
        var query = TargetQuery;
        if (query.Trim().Length < 1)
        {
            Candidates.Clear();
            return;
        }

        var hits = await _search.SearchAsync(query, SearchScope.All, 8);
        if (generation != _searchGeneration)
        {
            return;
        }

        Candidates.Clear();
        foreach (var hit in hits.Where(h => h.Id != _recordId))
        {
            Candidates.Add(new LinkCandidate(hit));
        }
    }
}
