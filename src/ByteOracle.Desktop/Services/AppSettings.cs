using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace ByteOracle.Desktop.Services;

/// <summary>A vault the user opened before. Only the path and display name are kept outside the vault.</summary>
public sealed record RecentVault(string Path, string Name, DateTime LastOpenedUtc);

/// <summary>
/// Unencrypted per-user preferences. Deliberately contains nothing sensitive:
/// everything about the vault's contents lives inside the encrypted database.
/// </summary>
public sealed class AppSettingsData
{
    public string? Language { get; set; }

    public List<RecentVault> RecentVaults { get; set; } = [];

    public double? WindowWidth { get; set; }

    public double? WindowHeight { get; set; }

    public bool WindowMaximized { get; set; }

    public bool ReduceMotion { get; set; }
}

public sealed partial class AppSettings(ILogger<AppSettings> logger)
{
    private const int MaxRecent = 8;

    public AppSettingsData Data { get; private set; } = new();

    public void Load()
    {
        try
        {
            if (File.Exists(AppPaths.SettingsFile))
            {
                Data = JsonSerializer.Deserialize(File.ReadAllText(AppPaths.SettingsFile), AppSettingsJsonContext.Default.AppSettingsData) ?? new();
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            LogLoadFailed(logger, ex);
            Data = new();
        }
    }

    public void Save()
    {
        try
        {
            var temp = AppPaths.SettingsFile + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(Data, AppSettingsJsonContext.Default.AppSettingsData));
            File.Move(temp, AppPaths.SettingsFile, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogSaveFailed(logger, ex);
        }
    }

    public void RememberVault(string path, string name)
    {
        Data.RecentVaults.RemoveAll(v => string.Equals(v.Path, path, StringComparison.Ordinal));
        Data.RecentVaults.Insert(0, new RecentVault(path, name, DateTime.UtcNow));
        if (Data.RecentVaults.Count > MaxRecent)
        {
            Data.RecentVaults.RemoveRange(MaxRecent, Data.RecentVaults.Count - MaxRecent);
        }

        Save();
    }

    public void ForgetVault(string path)
    {
        Data.RecentVaults.RemoveAll(v => string.Equals(v.Path, path, StringComparison.Ordinal));
        Save();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not read application settings; using defaults")]
    private static partial void LogLoadFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not save application settings")]
    private static partial void LogSaveFailed(ILogger logger, Exception exception);
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(AppSettingsData))]
internal sealed partial class AppSettingsJsonContext : JsonSerializerContext;
