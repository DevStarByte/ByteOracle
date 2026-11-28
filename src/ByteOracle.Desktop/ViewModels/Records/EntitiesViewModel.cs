using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Threading;
using ByteOracle.Application.Records;
using ByteOracle.Application.Relationships;
using ByteOracle.Application.Search;
using ByteOracle.Desktop.Localization;
using ByteOracle.Desktop.Services;
using ByteOracle.Domain.Common;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ByteOracle.Desktop.ViewModels.Records;

public sealed partial class EntityRow(EntityListItem item, TypeChoice type) : ObservableObject
{
    /// <summary>Profile photo thumbnail (owned by the media cache), or null.</summary>
    [ObservableProperty]
    private Avalonia.Media.Imaging.Bitmap? _portrait;

    public EntityListItem Item { get; } = item;

    public TypeChoice Type { get; } = type;

    public Guid Id => Item.Id;

    public IBrush SensitivityBrush => RecordLabels.SensitivityBrush(Item.Sensitivity);

    public string SensitivityLabel => RecordLabels.SensitivityLabel(Item.Sensitivity);

    public string Updated => RecordLabels.Relative(Item.UpdatedAtUtc);

    public bool HasSummary => Item.Summary.Length > 0;
}

/// <summary>Type filter chip; <see cref="Type"/> null means all types.</summary>
public sealed partial class TypeFilter(TypeChoice? type, string label, int count) : ObservableObject
{
    public TypeChoice? Type { get; } = type;

    public string Label { get; } = label;

    public string Icon => Type?.Icon ?? "layers";

    public IBrush? Brush => Type?.Brush;

    [ObservableProperty]
    private int _count = count;

    [ObservableProperty]
    private bool _isSelected;
}

public sealed partial class EntitiesViewModel : PageViewModel, IDisposable
{
    private readonly IEntityService _entities;
    private readonly ITaxonomyService _taxonomy;
    private readonly EditSessions _sessions;
    private readonly DialogService _dialogs;
    private readonly INotifier _notifier;
    private readonly IRelationshipService _relationships;
    private readonly ISearchService _search;
    private readonly RecordNavigator _navigator;
    private readonly AttachmentsFactory _attachments;
    private readonly MediaCache _media;
    private readonly IPlatformServices _platform;
    private readonly DispatcherTimer _filterDebounce;
    private List<TypeChoice> _types = [];
    private bool _suppressSelection;

    [ObservableProperty]
    private EntityRow? _selectedRow;

    [ObservableProperty]
    private EntityDetailViewModel? _detail;

    [ObservableProperty]
    private string _filterText = string.Empty;

    [ObservableProperty]
    private bool _showArchived;

    [ObservableProperty]
    private TypeFilter? _activeFilter;

    public EntitiesViewModel(IEntityService entities, ITaxonomyService taxonomy, EditSessions sessions, DialogService dialogs, INotifier notifier, IRelationshipService relationships, ISearchService search, RecordNavigator navigator, AttachmentsFactory attachments, MediaCache media, IPlatformServices platform, Application.Settings.IVaultSettings vaultSettings)
    {
        _platform = platform;
        Filter = new EntityFilterViewModel(vaultSettings);
        Filter.Changed += (_, _) =>
        {
            _filterDebounce?.Stop();
            _filterDebounce?.Start();
        };
        _media = media;
        _entities = entities;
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
    }

    public ObservableCollection<EntityRow> Rows { get; } = [];

    public ObservableCollection<TypeFilter> Filters { get; } = [];

    /// <summary>Advanced filters and saved views.</summary>
    public EntityFilterViewModel Filter { get; }

    public bool IsEmpty => Rows.Count == 0;

    public bool HasNoSelection => Detail is null;

    public Action? FocusTitle { get; set; }

    public override async Task ActivateAsync()
    {
        _types = (await _entities.ListTypesAsync()).Select(TypeChoice.From).ToList();
        var activeType = ActiveFilter?.Type?.Id;
        Filters.Clear();
        Filters.Add(new TypeFilter(null, Loc.Get("Entities.AllTypes"), 0));
        foreach (var type in _types)
        {
            Filters.Add(new TypeFilter(type, type.Label, 0));
        }

        ActiveFilter = Filters.FirstOrDefault(f => f.Type?.Id == activeType) ?? Filters[0];
        ActiveFilter.IsSelected = true;
        await Filter.LoadAsync([.. _types.Select(t => t.Info)], (await _taxonomy.ListTagsAsync()).Select(t => t.Name));
        await ReloadAsync();
    }

    public async Task OpenAsync(Guid id)
    {
        if (_types.Count == 0)
        {
            await ActivateAsync();
        }

        if (Rows.All(r => r.Id != id))
        {
            ShowArchived = ShowArchived || (await _entities.GetAsync(id))?.IsArchived == true;
            FilterText = string.Empty;
            SelectFilter(Filters[0]);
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

    partial void OnShowArchivedChanged(bool value) => _ = ReloadAsync();

    partial void OnSelectedRowChanged(EntityRow? value)
    {
        if (!_suppressSelection && value is not null)
        {
            _ = LoadDetailAsync(value.Id);
        }
    }

    partial void OnDetailChanged(EntityDetailViewModel? value) => OnPropertyChanged(nameof(HasNoSelection));

    [RelayCommand]
    private async Task SelectFilterAsync(TypeFilter filter)
    {
        SelectFilter(filter);
        await ReloadAsync();
    }

    [RelayCommand]
    private async Task CreateAsync()
    {
        await FlushAsync();
        var type = ActiveFilter?.Type ?? _types[0];
        var created = await _entities.CreateAsync(new EntityInput(
            Loc.Format("Entities.Untitled", type.Label), string.Empty, type.Id, Sensitivity.Internal, [], string.Empty, string.Empty));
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

        await _entities.SetPinnedAsync(Detail.Id, !Detail.IsPinned);
        Detail.IsPinned = !Detail.IsPinned;
        await ReloadAsync();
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
        await _entities.SetArchivedAsync(Detail.Id, archive);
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

        await _entities.DeleteAsync(detail.Id);
        _notifier.Info(Loc.Get("Record.DeletedToast"), detail.Title);
        ClearDetail();
        await ReloadAsync();
    }

    [RelayCommand]
    private Task SaveViewAsync() => Filter.SaveViewAsync(Filter.Current(ActiveFilter?.Type?.Id, FilterText, ShowArchived));

    [RelayCommand]
    private async Task ApplyViewAsync(SavedEntityView view)
    {
        var filter = view.Filter;
        FilterText = filter.Text ?? string.Empty;
        ShowArchived = filter.IncludeArchived;
        SelectFilter(Filters.FirstOrDefault(f => f.Type?.Id == filter.TypeId) ?? Filters[0]);
        Filter.Apply(filter);
        await ReloadAsync();
    }

    private void SelectFilter(TypeFilter filter)
    {
        if (ActiveFilter is not null)
        {
            ActiveFilter.IsSelected = false;
        }

        ActiveFilter = filter;
        filter.IsSelected = true;
    }

    private async Task ReloadAsync()
    {
        if (_types.Count == 0)
        {
            return;
        }

        var all = await _entities.ListAsync(Filter.Current(null, FilterText, ShowArchived).ToQuery());
        foreach (var filter in Filters)
        {
            filter.Count = filter.Type is null ? all.Count : all.Count(e => e.Type.Id == filter.Type.Id);
        }

        var typeId = ActiveFilter?.Type?.Id;
        var selected = Detail?.Id;
        _suppressSelection = true;
        Rows.Clear();
        foreach (var item in all.Where(e => typeId is null || e.Type.Id == typeId))
        {
            Rows.Add(new EntityRow(item, _types.FirstOrDefault(t => t.Id == item.Type.Id) ?? TypeChoice.From(item.Type)));
        }

        SelectedRow = Rows.FirstOrDefault(r => r.Id == selected);
        _suppressSelection = false;
        OnPropertyChanged(nameof(IsEmpty));
        foreach (var row in Rows.Where(r => r.Item.ProfileImageId is not null).ToList())
        {
            row.Portrait = await _media.GetThumbnailAsync(row.Item.ProfileImageId!.Value);
        }
    }

    private async Task LoadDetailAsync(Guid id)
    {
        await FlushAsync();
        var detail = await _entities.GetAsync(id);
        if (detail is null)
        {
            ClearDetail();
            return;
        }

        var tags = (await _taxonomy.ListTagsAsync()).Select(t => t.Name).ToList();
        Detail?.Dispose();
        var vm = new EntityDetailViewModel(detail, _entities, _types, tags, new ProfileFieldServices(_search, _navigator, _platform));
        vm.Saved += async (_, _) => await ReloadAsync();
        Detail = vm;
        await vm.AttachConnectionsAsync(new ConnectionsViewModel(vm.Id, _relationships, _search, _navigator, _notifier), _relationships, _search);
        var attachments = _attachments.CreateForEntity(vm.Id, detail.ProfileImageId);
        attachments.ProfileImageChanged += async (_, _) =>
        {
            vm.ProfileImageId = attachments.ProfileImageId;
            await LoadPortraitAsync(vm);
            await ReloadAsync();
        };
        vm.Attachments = attachments;
        await LoadPortraitAsync(vm);
        await attachments.LoadAsync();
    }

    private async Task LoadPortraitAsync(EntityDetailViewModel vm) =>
        vm.Portrait = vm.ProfileImageId is { } id ? await _media.GetThumbnailAsync(id) : null;

    private void ClearDetail()
    {
        Detail?.Dispose();
        Detail = null;
        _suppressSelection = true;
        SelectedRow = null;
        _suppressSelection = false;
    }
}
