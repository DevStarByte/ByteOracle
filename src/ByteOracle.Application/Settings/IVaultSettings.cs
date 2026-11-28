namespace ByteOracle.Application.Settings;

/// <summary>Typed access to settings stored inside the encrypted vault (unavailable while locked).</summary>
public interface IVaultSettings
{
    Task<T> GetAsync<T>(VaultSettingKey<T> key, CancellationToken cancellationToken = default);

    Task SetAsync<T>(VaultSettingKey<T> key, T value, CancellationToken cancellationToken = default);
}

/// <summary>A setting name together with its type and default value.</summary>
public sealed record VaultSettingKey<T>(string Name, T DefaultValue);

public static class VaultSettingKeys
{
    /// <summary>Minutes of inactivity before the vault locks itself. 0 disables auto-lock.</summary>
    public static readonly VaultSettingKey<int> AutoLockMinutes = new("security.autoLockMinutes", 10);

    /// <summary>Named entity filters, shown as saved views on the Entities page.</summary>
    public static readonly VaultSettingKey<List<Records.SavedEntityView>> SavedEntityViews = new("entities.savedViews", []);
}
