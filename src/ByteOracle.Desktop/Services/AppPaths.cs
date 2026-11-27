namespace ByteOracle.Desktop.Services;

/// <summary>
/// Per-OS locations for unencrypted application state (window layout, recent vault paths, logs).
/// Linux: ~/.config/ByteOracle and ~/.local/share/ByteOracle; Windows: %APPDATA%/%LOCALAPPDATA%;
/// macOS: ~/Library/Application Support.
/// Setting <c>BYTEORACLE_HOME</c> keeps everything under one folder (portable installs, tests).
/// </summary>
public static class AppPaths
{
    private static readonly string? PortableHome = Environment.GetEnvironmentVariable("BYTEORACLE_HOME");

    public static string ConfigDirectory { get; } = Ensure(PortableHome is { Length: > 0 }
        ? Path.Combine(PortableHome, "config")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ByteOracle"));

    public static string DataDirectory { get; } = Ensure(PortableHome is { Length: > 0 }
        ? Path.Combine(PortableHome, "data")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ByteOracle"));

    public static string LogDirectory { get; } = Ensure(Path.Combine(DataDirectory, "logs"));

    public static string SettingsFile => Path.Combine(ConfigDirectory, "settings.json");

    /// <summary>Suggested parent folder for new vaults.</summary>
    public static string DefaultVaultParent
    {
        get
        {
            var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (string.IsNullOrEmpty(documents))
            {
                documents = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            }

            return Path.Combine(documents, "ByteOracle");
        }
    }

    private static string Ensure(string path)
    {
        Directory.CreateDirectory(path);
        return path;
    }
}
