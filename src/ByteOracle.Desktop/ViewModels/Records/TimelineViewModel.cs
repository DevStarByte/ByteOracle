using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using ByteOracle.Application.Records;
using ByteOracle.Application.Relationships;
using ByteOracle.Application.Search;
using ByteOracle.Application.Timeline;
using ByteOracle.Desktop.Localization;
using ByteOracle.Desktop.Services;
using ByteOracle.Domain.Objects;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ByteOracle.Desktop.ViewModels.Records;

/// <summary>One row on the timeline; the first row of a year or month carries that heading.</summary>
public sealed class TimelineItem(TimelineEntry entry, bool showYear, bool showMonth)
{
    public TimelineEntry Entry { get; } = entry;

    public bool ShowYear { get; } = showYear;

    public bool ShowMonth { get; } = showMonth;

    private PartialDate Date => PartialDate.TryParse(Entry.Date, out var d) ? d : new PartialDate(1);

    public string YearLabel => Date.Year.ToString(CultureInfo.InvariantCulture);

    public string MonthLabel => Date.Month is { } m
        ? new DateTime(Date.Year, m, 1).ToString("MMMM", Loc.Instance.Culture)
        : Loc.Get("Timeline.SometimeInYear");

    /// <summary>Day number, or a dash when only the month or year is known.</summary>
    public string DayLabel => Date.Day?.ToString(CultureInfo.InvariantCulture) ?? "–";

    public string WeekdayLabel => Date is { Month: { } m, Day: { } d } ? new DateTime(Date.Year, m, d).ToString("ddd", Loc.Instance.Culture) : string.Empty;

    public string? TimeLabel => Entry.Time;

    public bool HasTime => Entry.Time is not null;

    public bool IsEvent => Entry.Source == TimelineSource.Event;

    public bool IsProfileDate => !IsEvent;

    public bool IsApproximate => Entry.IsApproximate;

    public string Title => Entry.Title;

    /// <summary>For profile dates: which field this is ("Date of birth", a custom field's name, …).</summary>
    public string? Subtitle => IsProfileDate ? Entry.FieldLabel ?? Loc.Get($"Field.{Entry.FieldKey}") : null;

    public bool HasNotes => Entry.Notes.Length > 0;

    public bool HasPlace => Entry.Place.Length > 0;

    public IReadOnlyList<LinkedRecord> Records { get; } = [.. entry.Records.Select(r => new LinkedRecord(r))];

    public bool HasRecords => Records.Count > 0 && IsEvent;
}

/// <summary>Timeline page: events and profile dates in order, filtered by record or text, with an event editor.</summary>
public sealed partial class TimelineViewModel : PageViewModel
{
    private readonly ITimelineService _timeline;
    private readonly ISearchService _search;
    private readonly IRelationshipService _relationships;
    private readonly RecordNavigator _navigator;
    private readonly INotifier _notifier;
    private readonly DialogService _dialogs;
    private readonly DispatcherTimer _reload;
    private readonly DispatcherTimer _recordSearch;
    private readonly DispatcherTimer _placeSearch;
    private readonly DispatcherTimer _involvedSearch;
    private bool _pickingPlace;

    [ObservableProperty]
    private string _filterText = string.Empty;

    [ObservableProperty]
    private bool _includeProfileDates = true;

    [ObservableProperty]
    private LinkedRecord? _recordFilter;

    [ObservableProperty]
    private string _recordQuery = string.Empty;

    // ---- editor
    [ObservableProperty]
    private bool _isEditorOpen;

    [ObservableProperty]
    private Guid? _editingId;

    [ObservableProperty]
    private string _editTitle = string.Empty;

    [ObservableProperty]
    private string _editDate = string.Empty;

    [ObservableProperty]
    private string _editTime = string.Empty;

    [ObservableProperty]
    private bool _editApproximate;

    [ObservableProperty]
    private string _editNotes = string.Empty;

    [ObservableProperty]
    private string _editPlace = string.Empty;

    [ObservableProperty]
    private Guid? _editPlaceId;

    [ObservableProperty]
    private string _involvedQuery = string.Empty;

    [ObservableProperty]
    private string? _errorMessage;

    public TimelineViewModel(ITimelineService timeline, ISearchService search, IRelationshipService relationships, RecordNavigator navigator, INotifier notifier, DialogService dialogs)
    {
        _relationships = relationships;
        _timeline = timeline;
        _search = search;
        _navigator = navigator;
        _notifier = notifier;
        _dialogs = dialogs;
        _reload = Debounce.Create(220, () => ReloadAsync());
        _recordSearch = Debounce.Create(170, () => SearchAsync(RecordQuery, RecordCandidates, null));
        _placeSearch = Debounce.Create(170, () => SearchAsync(EditPlace, PlaceCandidates, "location"));
        _involvedSearch = Debounce.Create(170, () => SearchAsync(InvolvedQuery, InvolvedCandidates, null));
        RecordCandidates.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasRecordCandidates));
        PlaceCandidates.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasPlaceCandidates));
        InvolvedCandidates.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasInvolvedCandidates));
    }

    public ObservableCollection<TimelineItem> Items { get; } = [];

    public ObservableCollection<LinkCandidate> RecordCandidates { get; } = [];

    public ObservableCollection<LinkCandidate> PlaceCandidates { get; } = [];

    public ObservableCollection<LinkCandidate> InvolvedCandidates { get; } = [];

    public ObservableCollection<LinkedRecord> EditRecords { get; } = [];

    public bool IsEmpty => Items.Count == 0;

    public bool HasRecordCandidates => RecordCandidates.Count > 0;

    public bool HasPlaceCandidates => PlaceCandidates.Count > 0;

    public bool HasInvolvedCandidates => InvolvedCandidates.Count > 0;

    public bool HasRecordFilter => RecordFilter is not null;

    public bool IsEditingExisting => EditingId is not null;

    public bool IsPlaceLinked => EditPlaceId is not null;

    public string DateHint => PartialDate.TryParse(EditDate, out var d) ? d.Format(Loc.Instance.Culture) : Loc.Get("FieldHint.Date");

    public string Summary => Loc.Format("Timeline.Summary", Items.Count(i => i.IsEvent), Items.Count(i => i.IsProfileDate));

    public override Task ActivateAsync() => ReloadAsync();

    /// <summary>Shows only what involves one record (from a profile's connections panel).</summary>
    public async Task ShowForRecordAsync(Guid id)
    {
        var graph = await _relationships.GetGraphAsync(new GraphQuery(id, 0, IncludeArchived: true));
        RecordFilter = graph.Nodes.FirstOrDefault(n => n.Id == id) is { } self ? new LinkedRecord(self) : null;
        await ReloadAsync();
    }

    partial void OnFilterTextChanged(string value) => Restart(_reload);

    partial void OnIncludeProfileDatesChanged(bool value) => _ = ReloadAsync();

    partial void OnRecordFilterChanged(LinkedRecord? value)
    {
        OnPropertyChanged(nameof(HasRecordFilter));
        RecordQuery = string.Empty;
        RecordCandidates.Clear();
    }

    partial void OnRecordQueryChanged(string value) => Restart(_recordSearch);

    partial void OnEditPlaceChanged(string value)
    {
        if (_pickingPlace)
        {
            return;
        }

        EditPlaceId = null;
        Restart(_placeSearch);
    }

    partial void OnEditPlaceIdChanged(Guid? value) => OnPropertyChanged(nameof(IsPlaceLinked));

    partial void OnEditDateChanged(string value) => OnPropertyChanged(nameof(DateHint));

    partial void OnInvolvedQueryChanged(string value) => Restart(_involvedSearch);

    partial void OnEditingIdChanged(Guid? value) => OnPropertyChanged(nameof(IsEditingExisting));

    [RelayCommand]
    private async Task PickRecordFilterAsync(LinkCandidate candidate)
    {
        RecordFilter = new LinkedRecord(ToRef(candidate.Hit));
        await ReloadAsync();
    }

    [RelayCommand]
    private async Task ClearRecordFilterAsync()
    {
        RecordFilter = null;
        await ReloadAsync();
    }

    [RelayCommand]
    private void NewEvent()
    {
        EditingId = null;
        EditTitle = string.Empty;
        EditDate = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        EditTime = string.Empty;
        EditApproximate = false;
        EditNotes = string.Empty;
        _pickingPlace = true;
        EditPlace = string.Empty;
        EditPlaceId = null;
        _pickingPlace = false;
        EditRecords.Clear();
        if (RecordFilter is { } involved)
        {
            EditRecords.Add(involved);
        }

        ErrorMessage = null;
        IsEditorOpen = true;
    }

    [RelayCommand]
    private Task OpenItemAsync(TimelineItem item)
    {
        if (item.IsEvent)
        {
            Edit(item.Entry);
            return Task.CompletedTask;
        }

        return item.Entry.Records is [{ } record, ..] ? _navigator.OpenAsync(record.Kind, record.Id) : Task.CompletedTask;
    }

    [RelayCommand]
    private Task OpenRecordAsync(LinkedRecord record) => _navigator.OpenAsync(record.Ref.Kind, record.Ref.Id);

    [RelayCommand]
    private void PickPlace(LinkCandidate candidate)
    {
        _pickingPlace = true;
        EditPlace = candidate.Hit.Title;
        EditPlaceId = candidate.Hit.Id;
        _pickingPlace = false;
        PlaceCandidates.Clear();
    }

    [RelayCommand]
    private void AddInvolved(LinkCandidate candidate)
    {
        if (EditRecords.All(r => r.Ref.Id != candidate.Hit.Id))
        {
            EditRecords.Add(new LinkedRecord(ToRef(candidate.Hit)));
        }

        InvolvedQuery = string.Empty;
        InvolvedCandidates.Clear();
    }

    [RelayCommand]
    private void RemoveInvolved(LinkedRecord record) => EditRecords.Remove(record);

    [RelayCommand]
    private void CloseEditor()
    {
        IsEditorOpen = false;
        ErrorMessage = null;
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        var input = new TimelineEventInput(EditTitle, EditDate, EditTime, EditApproximate, EditNotes, EditPlace, EditPlaceId, [.. EditRecords.Select(r => r.Ref.Id)]);
        try
        {
            var saved = EditingId is { } id ? await _timeline.UpdateAsync(id, input) : await _timeline.CreateAsync(input);
            _notifier.Success(Loc.Get(EditingId is null ? "Timeline.Added" : "Timeline.Saved"), saved.Title);
            IsEditorOpen = false;
            ErrorMessage = null;
            await ReloadAsync();
        }
        catch (RecordValidationException ex)
        {
            ErrorMessage = ex.Field switch
            {
                "title" => Loc.Get("Timeline.Error.Title"),
                "date" => Loc.Get("Timeline.Error.Date"),
                "time" => Loc.Get("Timeline.Error.Time"),
                _ => ex.Message,
            };
        }
    }

    [RelayCommand]
    private async Task DeleteAsync()
    {
        if (EditingId is not { } id)
        {
            return;
        }

        if (!await _dialogs.ConfirmAsync(Loc.Get("Timeline.DeleteTitle"), Loc.Format("Timeline.DeleteMessage", EditTitle), Loc.Get("Record.Delete"), isDanger: true))
        {
            return;
        }

        await _timeline.DeleteAsync(id);
        IsEditorOpen = false;
        await ReloadAsync();
    }

    private static void Restart(DispatcherTimer timer)
    {
        timer.Stop();
        timer.Start();
    }

    private static RecordRef ToRef(SearchHit hit) => new(hit.Id, hit.Kind, hit.RefCode, hit.Title, hit.TypeKey, hit.TypeColor, hit.TypeIcon, false);

    private void Edit(TimelineEntry entry)
    {
        EditingId = entry.EventId;
        EditTitle = entry.Title;
        EditDate = entry.Date;
        EditTime = entry.Time ?? string.Empty;
        EditApproximate = entry.IsApproximate;
        EditNotes = entry.Notes;
        _pickingPlace = true;
        EditPlace = entry.Place;
        EditPlaceId = entry.PlaceRecord?.Id;
        _pickingPlace = false;
        EditRecords.Clear();
        foreach (var record in entry.Records)
        {
            EditRecords.Add(new LinkedRecord(record));
        }

        ErrorMessage = null;
        IsEditorOpen = true;
    }

    private async Task ReloadAsync()
    {
        var entries = await _timeline.ListAsync(new TimelineQuery(RecordFilter?.Ref.Id, FilterText, IncludeProfileDates));
        Items.Clear();
        int? year = null;
        int? month = null;
        foreach (var entry in entries)
        {
            var date = PartialDate.TryParse(entry.Date, out var d) ? d : new PartialDate(1);
            var newYear = date.Year != year;
            var newMonth = newYear || date.Month != month;
            Items.Add(new TimelineItem(entry, newYear, newMonth));
            year = date.Year;
            month = date.Month;
        }

        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(Summary));
    }

    private async Task SearchAsync(string query, ObservableCollection<LinkCandidate> target, string? typeKey)
    {
        target.Clear();
        if (query.Trim().Length == 0)
        {
            return;
        }

        foreach (var hit in await _search.SearchAsync(query, typeKey is null ? SearchScope.All : SearchScope.Entities, 8))
        {
            if (hit.Kind != ObjectKind.File && (typeKey is null || hit.TypeKey == typeKey))
            {
                target.Add(new LinkCandidate(hit));
            }
        }
    }
}
