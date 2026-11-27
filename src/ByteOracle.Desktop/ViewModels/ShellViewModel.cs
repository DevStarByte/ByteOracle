using System.Collections.ObjectModel;
using ByteOracle.Application.Vault;
using ByteOracle.Desktop.Localization;
using ByteOracle.Desktop.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;

namespace ByteOracle.Desktop.ViewModels;

/// <summary>Sidebar entry. Pages are created lazily and kept for the lifetime of the unlocked session.</summary>
public sealed partial class NavItem(string key, string icon, Func<PageViewModel> factory, bool isSystem = false) : ObservableObject
{
    private PageViewModel? _page;

    public string Key { get; } = key;

    public string Icon { get; } = icon;

    public bool IsSystem { get; } = isSystem;

    public string Title => Loc.Get($"Nav.{Key}");

    public PageViewModel Page => _page ??= factory();

    public void RefreshTitle() => OnPropertyChanged(nameof(Title));
}

/// <summary>The main application frame shown while the vault is unlocked.</summary>
public sealed partial class ShellViewModel : ViewModelBase, IDisposable
{
    private readonly IVaultService _vault;
    private readonly AutoLockService _autoLock;

    [ObservableProperty]
    private NavItem? _selectedNav;

    [ObservableProperty]
    private PageViewModel? _currentPage;

    public ShellViewModel(IServiceProvider services, IVaultService vault, AutoLockService autoLock)
    {
        _vault = vault;
        _autoLock = autoLock;

        MainNav =
        [
            new NavItem("Dashboard", "layout-dashboard", services.GetRequiredService<DashboardViewModel>),
            new NavItem("Dossiers", "folder-open", () => new PlaceholderPageViewModel("Dossiers", "folder-open", 1)),
            new NavItem("Entities", "users", () => new PlaceholderPageViewModel("Entities", "users", 1)),
            new NavItem("Graph", "share-2", () => new PlaceholderPageViewModel("Graph", "share-2", 2)),
            new NavItem("Files", "files", () => new PlaceholderPageViewModel("Files", "files", 3)),
            new NavItem("Search", "search", () => new PlaceholderPageViewModel("Search", "search", 1)),
        ];
        SystemNav = [new NavItem("Settings", "settings", services.GetRequiredService<SettingsViewModel>, isSystem: true)];

        Palette = new CommandPaletteViewModel(this);
        Loc.Instance.CultureChanged += OnCultureChanged;
    }

    public ObservableCollection<NavItem> MainNav { get; }

    public ObservableCollection<NavItem> SystemNav { get; }

    public IEnumerable<NavItem> AllNav => MainNav.Concat(SystemNav);

    public CommandPaletteViewModel Palette { get; }

    public string VaultName => _vault.Current?.Name ?? string.Empty;

    public string VaultPath => _vault.Current?.FolderPath ?? string.Empty;

    public string CipherLabel => "SQLCIPHER 4 · AES-256";

    public string AutoLockLabel => (_autoLock.TimeoutMinutes > 0
        ? Loc.Format("Shell.AutoLockIn", $"{_autoLock.TimeoutMinutes}m")
        : Loc.Format("Shell.AutoLockIn", Loc.Get("Settings.AutoLock.Off"))).ToUpper(Loc.Instance.Culture);

    /// <summary>Selected item in the main section (null while a system page is active).</summary>
    public NavItem? SelectedMainNav
    {
        get => SelectedNav is { IsSystem: false } ? SelectedNav : null;
        set
        {
            if (value is not null)
            {
                SelectedNav = value;
            }
        }
    }

    public NavItem? SelectedSystemNav
    {
        get => SelectedNav is { IsSystem: true } ? SelectedNav : null;
        set
        {
            if (value is not null)
            {
                SelectedNav = value;
            }
        }
    }

    public Task InitializeAsync()
    {
        SelectedNav = MainNav[0];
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

    public void RefreshStatus() => OnPropertyChanged(nameof(AutoLockLabel));

    public void Dispose() => Loc.Instance.CultureChanged -= OnCultureChanged;

    [RelayCommand]
    private void Lock() => _vault.Lock();

    [RelayCommand]
    private void OpenPalette() => Palette.Open();

    partial void OnSelectedNavChanged(NavItem? value)
    {
        OnPropertyChanged(nameof(SelectedMainNav));
        OnPropertyChanged(nameof(SelectedSystemNav));
        if (value is null)
        {
            return;
        }

        CurrentPage = value.Page;
        _ = value.Page.ActivateAsync();
    }

    private void OnCultureChanged(object? sender, EventArgs e)
    {
        foreach (var item in AllNav)
        {
            item.RefreshTitle();
        }

        OnPropertyChanged(nameof(AutoLockLabel));
        _ = CurrentPage?.ActivateAsync();
    }
}
