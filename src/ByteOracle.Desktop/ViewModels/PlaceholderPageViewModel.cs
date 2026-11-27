using ByteOracle.Desktop.Localization;

namespace ByteOracle.Desktop.ViewModels;

/// <summary>Stand-in for sections delivered in later phases. Never silently hidden: it states when it arrives.</summary>
public sealed class PlaceholderPageViewModel(string key, string icon, int phase) : PageViewModel
{
    public string Icon { get; } = icon;

    public string Title => Loc.Get($"Nav.{key}");

    public string Description => Loc.Get($"Placeholder.{key}");

    public string PhaseLabel => Loc.Format("Placeholder.Phase", phase);

    public override Task ActivateAsync()
    {
        OnPropertyChanged(string.Empty);
        return Task.CompletedTask;
    }
}
