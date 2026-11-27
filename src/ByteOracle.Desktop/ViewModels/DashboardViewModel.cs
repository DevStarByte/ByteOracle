using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using ByteOracle.Application.Dashboard;
using ByteOracle.Application.Vault;
using ByteOracle.Desktop.Controls;
using ByteOracle.Desktop.Localization;
using ByteOracle.Domain.Activity;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ByteOracle.Desktop.ViewModels;

public sealed record StatTile(string Label, string Icon, int Value)
{
    public string ValueDisplay => Value.ToString("N0", CultureInfo.CurrentCulture);
}

/// <summary>One row of the event stream. <see cref="Tone"/> marks security events in signal color.</summary>
public sealed record ActivityRow(string Time, string Date, string Action, string Subject, string Icon, IBrush Tone);

public sealed record TypeRow(string Label, string Icon, IBrush Color, int Count);

public sealed record StatusRow(string Label, string Value);

public sealed record QuickRow(Guid Id, string RefCode, string Title, bool IsPinned, string StatusLabel, IBrush StatusBrush, string Updated);

public sealed partial class DashboardViewModel(IDashboardQueries queries, IVaultService vault, Services.RecordNavigator navigator) : PageViewModel
{
    private static readonly IBrush SignalTone = new SolidColorBrush(Color.Parse("#00E5FF"));
    private static readonly IBrush NeutralTone = new SolidColorBrush(Color.Parse("#5F6F82"));
    private static readonly IBrush TraceTone = new SolidColorBrush(Color.Parse("#1677FF"));
    private static readonly IBrush AlertTone = new SolidColorBrush(Color.Parse("#FF3B55"));

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private IReadOnlyList<ActivityBar> _activityBars = [];

    [ObservableProperty]
    private IReadOnlyList<CoreTypeNode> _coreTypes = [];

    [ObservableProperty]
    private IReadOnlyList<CoreSatellite> _coreSatellites = [];

    [ObservableProperty]
    private IReadOnlyList<CoreTypeLink> _coreTypeLinks = [];

    [ObservableProperty]
    private int _activityTotal;

    public ObservableCollection<StatTile> Stats { get; } = [];

    public ObservableCollection<ActivityRow> Activity { get; } = [];

    public ObservableCollection<TypeRow> EntityTypes { get; } = [];

    public ObservableCollection<StatusRow> Status { get; } = [];

    public ObservableCollection<QuickRow> QuickAccess { get; } = [];

    public bool HasQuickAccess => QuickAccess.Count > 0;

    public bool HasActivity => Activity.Count > 0;

    public string VaultName => vault.Current?.Name ?? string.Empty;

    public string VaultShortId => vault.Current?.VaultId.ToString("N")[..8].ToUpperInvariant() ?? string.Empty;

    public string RecordsUnit => Loc.Get("Dashboard.RecordsUnit");

    public string EventsUnit => Loc.Get("Dashboard.EventsUnit");

    public string EventsUnitSingular => Loc.Get("Dashboard.EventsUnitOne");

    public string ActivityTotalLabel => Loc.Format(ActivityTotal == 1 ? "Dashboard.ActivityTotalOne" : "Dashboard.ActivityTotal", ActivityTotal);

    public override async Task ActivateAsync()
    {
        IsLoading = true;
        try
        {
            var snapshot = await queries.GetSnapshotAsync();
            Stats.Clear();
            Stats.Add(new StatTile(Loc.Get("Dashboard.Dossiers"), "folder-open", snapshot.DossierCount));
            Stats.Add(new StatTile(Loc.Get("Dashboard.Entities"), "users", snapshot.EntityCount));
            Stats.Add(new StatTile(Loc.Get("Dashboard.Documents"), "files", snapshot.FileCount));
            Stats.Add(new StatTile(Loc.Get("Dashboard.Links"), "share-2", snapshot.RelationshipCount));

            Activity.Clear();
            foreach (var item in snapshot.RecentActivity)
            {
                var local = item.OccurredAtUtc.ToLocalTime();
                Activity.Add(new ActivityRow(
                    local.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
                    local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    Loc.Get($"Activity.{item.Action}"),
                    item.ObjectTitle ?? string.Empty,
                    IconFor(item.Action),
                    ToneFor(item.Action)));
            }

            EntityTypes.Clear();
            var nodes = new List<CoreTypeNode>();
            foreach (var type in snapshot.EntityTypes)
            {
                var label = TypeLabel(type.Key, type.Label);
                var color = Color.Parse(type.Color);
                EntityTypes.Add(new TypeRow(label, type.Icon, new SolidColorBrush(color), type.Count));
                nodes.Add(new CoreTypeNode(type.Key, label, color, type.Count));
            }

            CoreTypes = nodes;
            CoreSatellites = snapshot.CoreEntities.Select(e => new CoreSatellite(e.TypeKey)).ToList();
            CoreTypeLinks = snapshot.TypeLinks.Select(l => new CoreTypeLink(l.TypeA, l.TypeB, l.Count)).ToList();
            ActivityBars = snapshot.ActivityByDay.Select(d => new ActivityBar(d.Day, d.Count)).ToList();
            ActivityTotal = snapshot.ActivityByDay.Sum(d => d.Count);

            QuickAccess.Clear();
            foreach (var d in snapshot.QuickAccess)
            {
                var status = (Domain.Objects.DossierStatus)d.Status;
                QuickAccess.Add(new QuickRow(d.Id, d.RefCode, d.Title, d.IsPinned,
                    Records.RecordLabels.Status(status), Records.RecordLabels.StatusBrush(status), Records.RecordLabels.Relative(d.UpdatedAtUtc)));
            }

            OnPropertyChanged(nameof(HasQuickAccess));
            Status.Clear();
            Status.Add(new StatusRow(Loc.Get("Dashboard.Cipher"), "SQLCipher 4 · AES-256"));
            Status.Add(new StatusRow(Loc.Get("Dashboard.Kdf"), "Argon2id"));
            Status.Add(new StatusRow(Loc.Get("Dashboard.DatabaseSize"), FormatBytes(snapshot.DatabaseBytes)));
            Status.Add(new StatusRow(
                Loc.Get("Dashboard.LastUnlock"),
                snapshot.LastUnlockedUtc?.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "—"));
            Status.Add(new StatusRow(Loc.Get("Dashboard.Created"), vault.Current?.CreatedAtUtc.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "—"));
            Status.Add(new StatusRow(Loc.Get("Dashboard.Network"), Loc.Get("Dashboard.NetworkOffline")));

            OnPropertyChanged(nameof(HasActivity));
            OnPropertyChanged(nameof(RecordsUnit));
            OnPropertyChanged(nameof(EventsUnit));
            OnPropertyChanged(nameof(EventsUnitSingular));
            OnPropertyChanged(nameof(ActivityTotalLabel));
        }
        finally
        {
            IsLoading = false;
        }
    }

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private Task OpenDossierAsync(QuickRow? row) =>
        row is null ? Task.CompletedTask : navigator.OpenAsync(Domain.Objects.ObjectKind.Dossier, row.Id);

    internal static string FormatBytes(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024.0:F1} KB"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024.0 * 1024):F1} MB"),
    };

    private static string TypeLabel(string key, string fallback)
    {
        var label = Loc.Instance[$"EntityType.{key}"];
        return label.StartsWith('[') ? fallback : label;
    }

    private static string IconFor(ActivityAction action) => action switch
    {
        ActivityAction.VaultCreated => "shield-check",
        ActivityAction.VaultUnlocked => "unlock",
        ActivityAction.VaultLocked => "lock",
        ActivityAction.PasswordChanged => "key-round",
        ActivityAction.Linked or ActivityAction.Unlinked => "share-2",
        ActivityAction.FileAttached => "file-text",
        ActivityAction.Deleted => "x",
        _ => "activity",
    };

    private static IBrush ToneFor(ActivityAction action) => action switch
    {
        ActivityAction.VaultCreated or ActivityAction.VaultUnlocked or ActivityAction.PasswordChanged => SignalTone,
        ActivityAction.Linked or ActivityAction.Unlinked => TraceTone,
        ActivityAction.Deleted => AlertTone,
        _ => NeutralTone,
    };
}
