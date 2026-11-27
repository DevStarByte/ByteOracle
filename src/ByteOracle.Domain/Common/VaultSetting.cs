namespace ByteOracle.Domain.Common;

/// <summary>Key/value setting stored inside the encrypted vault database.</summary>
public sealed class VaultSetting
{
    public VaultSetting(string key, string valueJson)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        Key = key;
        ValueJson = valueJson;
    }

    public string Key { get; private set; }

    public string ValueJson { get; set; }
}
