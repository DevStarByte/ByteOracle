using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using ByteOracle.Application.Dashboard;
using ByteOracle.Application.Vault;
using ByteOracle.Desktop.Localization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ByteOracle.Desktop.ViewModels;

public sealed record StatTile(string Label, string Icon, int Value)
{
    public string Overline => Label.ToUpper(Loc.Instance.Culture);

    public string ValueDisplay => Value.ToString("N0", CultureInfo.CurrentCulture);
}

public sealed record ActivityRow(string Time, string Date, string Action, string Subject, string Icon);

public sealed record TypeRow(string Label, string Icon, IBrush Color, int Count);

public sealed partial class DashboardViewModel(IDashboardQueries queries, IVaultService vault) : PageViewModel
{
    [ObservableProperty]
    private bool _isLoading;

    public ObservableCollection<StatTile> Stats { get; } = [];

    public ObservableCollection<ActivityRow> Activity { get; } = [];

    public ObservableCollection<TypeRow> EntityTypes { get; } = [];

    public bool HasActivity => Activity.Count > 0;

    public string VaultName => vault.Current?.Name ?? string.Empty;

    public string VaultId => vault.Current?.VaultId.ToString("D").ToUpperInvariant() ?? string.Empty;

    public string VaultPath => vault.Current?.FolderPath ?? string.Empty;

    public string VaultCreated => vault.Current?.CreatedAtUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture) ?? string.Empty;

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
                    local.ToString("d", CultureInfo.CurrentCulture),
                    Loc.Get($"Activity.{item.Action}"),
                    item.ObjectTitle ?? string.Empty,
                    IconFor(item.Action)));
            }

            EntityTypes.Clear();
            foreach (var type in snapshot.EntityTypes)
            {
                var label = Loc.Instance[$"EntityType.{type.Key}"];
                EntityTypes.Add(new TypeRow(
                    label.StartsWith('[') ? type.Label : label,
                    type.Icon,
                    new SolidColorBrush(Color.Parse(type.Color)),
                    type.Count));
            }

            OnPropertyChanged(nameof(HasActivity));
            OnPropertyChanged(nameof(VaultCreated));
        }
        finally
        {
            IsLoading = false;
        }
    }

    private static string IconFor(Domain.Activity.ActivityAction action) => action switch
    {
        Domain.Activity.ActivityAction.VaultCreated => "shield-check",
        Domain.Activity.ActivityAction.VaultUnlocked => "unlock",
        Domain.Activity.ActivityAction.VaultLocked => "lock",
        Domain.Activity.ActivityAction.PasswordChanged => "key-round",
        Domain.Activity.ActivityAction.Linked or Domain.Activity.ActivityAction.Unlinked => "share-2",
        Domain.Activity.ActivityAction.FileAttached => "file-text",
        _ => "activity",
    };
}
