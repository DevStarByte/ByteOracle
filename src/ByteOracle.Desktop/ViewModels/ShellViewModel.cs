using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using ByteOracle.Application.Vault;
using ByteOracle.Desktop.Localization;
using ByteOracle.Desktop.Services;
using ByteOracle.Desktop.ViewModels.Records;
using ByteOracle.Domain.Objects;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;

namespace ByteOracle.Desktop.ViewModels;

/// <summary>Sidebar entry. Pages are created lazily and kept for the lifetime of the unlocked session.</summary>
public sealed partial class NavItem(string key, string icon, Func<PageViewModel> factory) : ObservableObject
{
    private PageViewModel? _page;

    public string Key { get; } = key;

    public string Icon { get; } = icon;

    public string Title => Loc.Get($"Nav.{Key}");

    public PageViewModel Page => _page ??= factory();

    /// <summary>The page if it has been opened, without creating it.</summary>
    public PageViewModel? PageIfCreated => _page;

    public void RefreshTitle() => OnPropertyChanged(nameof(Title));
}

/// <summary>A titled group of sidebar entries. Selection is shared across all sections via the shell.</summary>
public sealed partial class NavSection(ShellViewModel shell, string titleKey, IReadOnlyList<NavItem> items) : ObservableObject
{
    public string Title => Loc.Get(titleKey);

    public IReadOnlyList<NavItem> Items { get; } = items;

    public NavItem? Selected
    {
        get => shell.SelectedNav is { } nav && Items.Contains(nav) ? nav : null;
        set
        {
            if (value is not null)
            {
                shell.SelectedNav = value;
            }
        }
    }

    internal void Refresh()
    {
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(Title));
    }
}

/// <summary>The main application frame shown while the vault is unlocked.</summary>
public sealed partial class ShellViewModel : ViewModelBase, IDisposable
{
    private readonly IVaultService _vault;
    private readonly AutoLockService _autoLock;
    private readonly EditSessions _sessions;
    private readonly RecordNavigator _navigator;
    private readonly DispatcherTimer _clock;
    private readonly DateTime _sessionStartUtc = DateTime.UtcNow;

    [ObservableProperty]
    private NavItem? _selectedNav;

    [ObservableProperty]
    private PageViewModel? _currentPage;

    [ObservableProperty]
    private string _utcClock = string.Empty;

    [ObservableProperty]
    private string _sessionTime = "00:00:00";

    [ObservableProperty]
    private string _autoLockRemaining = string.Empty;

    /// <summary>0–1 share of the auto-lock window still left (1 right after input).</summary>
    [ObservableProperty]
    private double _autoLockFraction = 1;

    [ObservableProperty]
    private string _memoryLabel = string.Empty;

    public ShellViewModel(
        IServiceProvider services,
        IVaultService vault,
        AutoLockService autoLock,
        EditSessions sessions,
        RecordNavigator navigator,
        DialogService dialogs,
        MediaViewerService mediaViewer,
        Application.Search.ISearchService searchService)
    {
        MediaViewer = mediaViewer;
        _vault = vault;
        _autoLock = autoLock;
        _sessions = sessions;
        _navigator = navigator;
        Dialogs = dialogs;

        var dashboard = new NavItem("Dashboard", "layout-dashboard", services.GetRequiredService<DashboardViewModel>);
        var dossiers = new NavItem("Dossiers", "folder-open", services.GetRequiredService<DossiersViewModel>);
        var entities = new NavItem("Entities", "users", services.GetRequiredService<EntitiesViewModel>);
        var graph = new NavItem("Graph", "share-2", services.GetRequiredService<NetworkViewModel>);
        var search = new NavItem("Search", "search", services.GetRequiredService<SearchViewModel>);
        var timeline = new NavItem("Timeline", "history", services.GetRequiredService<TimelineViewModel>);
        var map = new NavItem("Map", "map", services.GetRequiredService<MapViewModel>);
        var files = new NavItem("Files", "files", services.GetRequiredService<DocumentsViewModel>);
        var settings = new NavItem("Settings", "settings", services.GetRequiredService<SettingsViewModel>);
        var types = new NavItem("Types", "boxes", services.GetRequiredService<EntityTypesViewModel>);

        Sections =
        [
            new NavSection(this, "Nav.Section.Intelligence", [dashboard, dossiers, entities]),
            new NavSection(this, "Nav.Section.Analysis", [graph, timeline, map, search]),
            new NavSection(this, "Nav.Section.Archive", [files]),
        ];
        SystemSection = new NavSection(this, "Nav.Section.System", [types, settings]);

        Palette = new CommandPaletteViewModel(this, searchService, navigator);
        _navigator.Attach(OpenRecordAsync, ShowInNetworkAsync, ShowInTimelineAsync);
        Loc.Instance.CultureChanged += OnCultureChanged;

        _clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _clock.Tick += (_, _) => Tick();
        Tick();
        _clock.Start();
    }

    public ObservableCollection<NavSection> Sections { get; }

    public NavSection SystemSection { get; }

    public IEnumerable<NavItem> AllNav => Sections.SelectMany(s => s.Items).Concat(SystemSection.Items);

    public CommandPaletteViewModel Palette { get; }

    public DialogService Dialogs { get; }

    public MediaViewerService MediaViewer { get; }

    public string VaultName => _vault.Current?.Name ?? string.Empty;

    public string VaultPath => _vault.Current?.FolderPath ?? string.Empty;

    /// <summary>First block of the vault id, used as a short node identifier.</summary>
    public string VaultShortId => _vault.Current?.VaultId.ToString("N")[..8].ToUpperInvariant() ?? string.Empty;

    public string CipherLabel => "sqlcipher4 / aes-256";

    public string KdfLabel => "argon2id";

    public string AppVersion => typeof(ShellViewModel).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    public bool AutoLockEnabled => _autoLock.TimeoutMinutes > 0;

    public Task InitializeAsync()
    {
        SelectedNav = Sections[0].Items[0];
        return Task.CompletedTask;
    }

    public void Navigate(string key)
    {
        var target = AllNav.FirstOrDefault(n => n.Key == key);
        if (target is not null)
        {
            SelectedNav = target;
        }
    }

    public void RefreshStatus()
    {
        OnPropertyChanged(nameof(AutoLockEnabled));
        Tick();
    }

    public void Dispose()
    {
        _clock.Stop();
        MediaViewer.Close();
        _navigator.Detach();
        Loc.Instance.CultureChanged -= OnCultureChanged;
        foreach (var item in AllNav)
        {
            (item.PageIfCreated as IDisposable)?.Dispose();
        }
    }

    /// <summary>Navigates to the page that owns the record and opens it there.</summary>
    public async Task OpenRecordAsync(ObjectKind kind, Guid id)
    {
        var key = kind switch
        {
            ObjectKind.Entity => "Entities",
            ObjectKind.File => "Files",
            _ => "Dossiers",
        };
        var item = AllNav.First(n => n.Key == key);
        if (SelectedNav != item)
        {
            SelectedNav = item;
        }

        switch (item.Page)
        {
            case DossiersViewModel dossiers:
                await dossiers.OpenAsync(id);
                break;
            case EntitiesViewModel entities:
                await entities.OpenAsync(id);
                break;
            case DocumentsViewModel documents:
                await documents.OpenAsync(id);
                break;
        }
    }

    /// <summary>Opens the timeline filtered to a record.</summary>
    public async Task ShowInTimelineAsync(Guid id)
    {
        var item = AllNav.First(n => n.Key == "Timeline");
        SelectedNav = item;
        if (item.Page is TimelineViewModel timeline)
        {
            await timeline.ShowForRecordAsync(id);
        }
    }

    /// <summary>Opens the network page centred on a record.</summary>
    public async Task ShowInNetworkAsync(Guid id)
    {
        var item = AllNav.First(n => n.Key == "Graph");
        SelectedNav = item;
        if (item.Page is NetworkViewModel network)
        {
            await network.ShowAsync(id);
        }
    }

    [RelayCommand]
    private async Task LockAsync()
    {
        // Pending autosaves are written before the keys are discarded.
        await _sessions.FlushAllAsync();
        _vault.Lock();
    }

    [RelayCommand]
    private void OpenPalette() => Palette.Open();

    partial void OnSelectedNavChanged(NavItem? value)
    {
        foreach (var section in Sections.Append(SystemSection))
        {
            section.Refresh();
        }

        if (value is null)
        {
            return;
        }

        CurrentPage = value.Page;
        _ = value.Page.ActivateAsync();
    }

    private void Tick()
    {
        var now = DateTime.UtcNow;
        UtcClock = now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " UTC";
        SessionTime = (now - _sessionStartUtc).ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture);
        MemoryLabel = $"{Environment.WorkingSet / (1024 * 1024)} MB";

        if (_autoLock.Remaining is { } remaining)
        {
            var clamped = remaining < TimeSpan.Zero ? TimeSpan.Zero : remaining;
            AutoLockRemaining = clamped.ToString(@"mm\:ss", CultureInfo.InvariantCulture);
            AutoLockFraction = Math.Clamp(clamped.TotalSeconds / (_autoLock.TimeoutMinutes * 60.0), 0, 1);
        }
        else
        {
            AutoLockRemaining = Loc.Get("Settings.AutoLock.Off");
            AutoLockFraction = 1;
        }

        OnPropertyChanged(nameof(AutoLockEnabled));
    }

    private void OnCultureChanged(object? sender, EventArgs e)
    {
        foreach (var item in AllNav)
        {
            item.RefreshTitle();
        }

        foreach (var section in Sections.Append(SystemSection))
        {
            section.Refresh();
        }

        Tick();
        _ = CurrentPage?.ActivateAsync();
    }
}
