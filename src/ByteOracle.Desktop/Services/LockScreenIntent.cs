namespace ByteOracle.Desktop.Services;

/// <summary>
/// Hand-over from the unlocked app to the next lock screen, e.g. "Delete this vault" in Settings
/// locks the vault and asks the lock screen to open the delete step for it.
/// </summary>
public sealed class LockScreenIntent
{
    public string? DeleteVaultPath { get; set; }

    public string? TakeDeleteRequest()
    {
        var path = DeleteVaultPath;
        DeleteVaultPath = null;
        return path;
    }
}
