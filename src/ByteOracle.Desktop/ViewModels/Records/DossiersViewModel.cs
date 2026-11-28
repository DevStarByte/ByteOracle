using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Threading;
using ByteOracle.Application.Records;
using ByteOracle.Application.Relationships;
using ByteOracle.Application.Search;
using ByteOracle.Desktop.Localization;
using ByteOracle.Desktop.Services;
using ByteOracle.Domain.Common;
using ByteOracle.Domain.Objects;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ByteOracle.Desktop.ViewModels.Records;

public sealed record DossierRow(DossierListItem Item)
{
    public Guid Id => Item.Id;

    public string StatusLabel => RecordLabels.Status(Item.Status);

    public IBrush StatusBrush => RecordLabels.StatusBrush(Item.Status);

    public IBrush SensitivityBrush => RecordLabels.SensitivityBrush(Item.Sensitivity);

    public string SensitivityLabel => RecordLabels.SensitivityLabel(Item.Sensitivity);

    public string Updated => RecordLabels.Relative(Item.UpdatedAtUtc);

    public string TagLine => string.Join("  ", Item.Tags.Select(t => "#" + t.Name));

    public bool HasTags => Item.Tags.Count > 0;
}

/// <summary>A status filter button; <see cref="Value"/> null means all.</summary>
public sealed record StatusFilter(DossierStatus? Value, string Label);

public sealed partial class DossiersViewModel : PageViewModel, IDisposable
{
    private readonly IDossierService _dossiers;
    private readonly ITaxonomyService _taxonomy;
    private readonly EditSessions _sessions;
    private readonly DialogService _dialogs;
    private readonly INotifier _notifier;
    private readonly IRelationshipService _relationships;
    private readonly ISearchService _search;
    private readonly RecordNavigator _navigator;
    private readonly AttachmentsFactory _attachments;
    private readonly DispatcherTimer _filterDebounce;
    private bool _suppressSelection;
    private bool _quiet;

    [ObservableProperty]
    private DossierRow? _selectedRow;

    [ObservableProperty]
    private DossierDetailViewModel? _detail;

    [ObservableProperty]
    private string _filterText = string.Empty;

    [ObservableProperty]
    private StatusFilter? _statusFilter;

    [ObservableProperty]
    private bool _showArchived;

    [ObservableProperty]
    private bool _isLoading;

    public DossiersViewModel(IDossierService dossiers, ITaxonomyService taxonomy, EditSessions sessions, DialogService dialogs, INotifier notifier, IRelationshipService relationships, ISearchService search, RecordNavigator navigator, AttachmentsFactory attachments)
    {
        _dossiers = dossiers;
        _taxonomy = taxonomy;
        _sessions = sessions;
        _dialogs = dialogs;
        _notifier = notifier;
        _relationships = relationships;
        _search = search;
        _navigator = navigator;
        _attachments = attachments;
        _filterDebounce = Debounce.Create(220, () => ReloadAsync());
        _sessions.Register(FlushAsync);
        BuildStatusFilters();
    }

    public ObservableCollection<DossierRow> Rows { get; } = [];

    public List<StatusFilter> StatusFilters { get; private set; } = [];

    public bool IsEmpty => Rows.Count == 0 && !IsLoading;

    public bool HasNoSelection => Detail is null;

    /// <summary>Set by the view: moves keyboard focus into the title after creating a record.</summary>
    public Action? FocusTitle { get; set; }

    public override async Task ActivateAsync()
    {
        BuildStatusFilters();
        await ReloadAsync();
    }

    /// <summary>Opens a specific dossier (from search, dashboard or the command palette).</summary>
    public async Task OpenAsync(Guid id)
    {
        if (Rows.All(r => r.Id != id))
        {
            ShowArchived = ShowArchived || (await _dossiers.GetAsync(id))?.IsArchived == true;
            FilterText = string.Empty;
            StatusFilter = StatusFilters[0];
            await ReloadAsync();
        }

        _suppressSelection = true;
        SelectedRow = Rows.FirstOrDefault(r => r.Id == id);
        _suppressSelection = false;
        await LoadDetailAsync(id);
    }

    public Task FlushAsync() => Detail?.FlushAsync() ?? Task.CompletedTask;

    public void Dispose()
    {
        _sessions.Unregister(FlushAsync);
        _filterDebounce.Stop();
        Detail?.Dispose();
    }

    partial void OnFilterTextChanged(string value)
    {
        _filterDebounce.Stop();
        _filterDebounce.Start();
    }

    partial void OnStatusFilterChanged(StatusFilter? value)
    {
        if (!_quiet)
        {
            _ = ReloadAsync();
        }
    }

    partial void OnShowArchivedChanged(bool value) => _ = ReloadAsync();

    partial void OnSelectedRowChanged(DossierRow? value)
    {
        if (!_suppressSelection && value is not null)
        {
            _ = LoadDetailAsync(value.Id);
        }
    }

    partial void OnDetailChanged(DossierDetailViewModel? value) => OnPropertyChanged(nameof(HasNoSelection));

    [RelayCommand]
    private async Task CreateAsync()
    {
        await FlushAsync();
        var created = await _dossiers.CreateAsync(new DossierInput(
            Loc.Get("Dossiers.Untitled"), string.Empty, DossierStatus.Open, Sensitivity.Internal, null, [], string.Empty, string.Empty));
        StatusFilter = StatusFilters[0];
        FilterText = string.Empty;
        await ReloadAsync();
        await OpenAsync(created.Id);
        FocusTitle?.Invoke();
    }

    [RelayCommand]
    private async Task TogglePinAsync()
    {
        if (Detail is null)
        {
            return;
        }

        await _dossiers.SetPinnedAsync(Detail.Id, !Detail.IsPinned);
        Detail.IsPinned = !Detail.IsPinned;
        await RefreshRowAsync(Detail.Id);
    }

    [RelayCommand]
    private async Task ToggleArchiveAsync()
    {
        if (Detail is null)
        {
            return;
        }

        await Detail.FlushAsync();
        var archive = !Detail.IsArchived;
        await _dossiers.SetArchivedAsync(Detail.Id, archive);
        _notifier.Info(Loc.Get(archive ? "Record.ArchivedToast" : "Record.RestoredToast"), Detail.Title);
        Detail.IsArchived = archive;
        if (archive && !ShowArchived)
        {
            ClearDetail();
        }

        await ReloadAsync();
    }

    [RelayCommand]
    private async Task DeleteAsync()
    {
        if (Detail is not { } detail)
        {
            return;
        }

        var confirmed = await _dialogs.ConfirmAsync(
            Loc.Get("Record.DeleteTitle"),
            Loc.Format("Record.DeleteMessage", detail.Title, detail.RefCode),
            Loc.Get("Record.Delete"),
            isDanger: true);
        if (!confirmed)
        {
            return;
        }

        await _dossiers.DeleteAsync(detail.Id);
        _notifier.Info(Loc.Get("Record.DeletedToast"), detail.Title);
        ClearDetail();
        await ReloadAsync();
    }

    private async Task ReloadAsync()
    {
        IsLoading = true;
        try
        {
            var items = await _dossiers.ListAsync(new DossierQuery(FilterText, StatusFilter?.Value, IncludeArchived: ShowArchived));
            var selected = Detail?.Id;
            _suppressSelection = true;
            Rows.Clear();
            foreach (var item in items)
            {
                Rows.Add(new DossierRow(item));
            }

            SelectedRow = Rows.FirstOrDefault(r => r.Id == selected);
            _suppressSelection = false;
        }
        finally
        {
            IsLoading = false;
            OnPropertyChanged(nameof(IsEmpty));
        }
    }

    private async Task LoadDetailAsync(Guid id)
    {
        await FlushAsync();
        var detail = await _dossiers.GetAsync(id);
        if (detail is null)
        {
            ClearDetail();
            return;
        }

        var categories = await _taxonomy.ListCategoriesAsync();
        var tags = (await _taxonomy.ListTagsAsync()).Select(t => t.Name).ToList();
        Detail?.Dispose();
        var vm = new DossierDetailViewModel(detail, _dossiers, _taxonomy, categories, tags);
        vm.Saved += async (_, _) => await RefreshRowAsync(vm.Id);
        Detail = vm;
        await vm.AttachConnectionsAsync(new ConnectionsViewModel(vm.Id, _relationships, _search, _navigator, _notifier), _relationships, _search);
        vm.Attachments = _attachments.Create(vm.Id);
        await vm.Attachments.LoadAsync();
    }

    private async Task RefreshRowAsync(Guid id)
    {
        var index = Rows.ToList().FindIndex(r => r.Id == id);
        if (index < 0)
        {
            return;
        }

        var items = await _dossiers.ListAsync(new DossierQuery(IncludeArchived: true));
        if (items.FirstOrDefault(i => i.Id == id) is { } item)
        {
            _suppressSelection = true;
            Rows[index] = new DossierRow(item);
            SelectedRow = Rows[index];
            _suppressSelection = false;
        }
    }

    private void ClearDetail()
    {
        Detail?.Dispose();
        Detail = null;
        _suppressSelection = true;
        SelectedRow = null;
        _suppressSelection = false;
    }

    private void BuildStatusFilters()
    {
        var current = StatusFilter?.Value;
        StatusFilters = [new StatusFilter(null, Loc.Get("Dossiers.All")), .. Enum.GetValues<DossierStatus>().Select(s => new StatusFilter(s, RecordLabels.Status(s)))];
        OnPropertyChanged(nameof(StatusFilters));
        _quiet = true;
        StatusFilter = StatusFilters.First(f => f.Value == current);
        _quiet = false;
    }
}
