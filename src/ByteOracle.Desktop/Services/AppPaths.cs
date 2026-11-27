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

    /// <summary>
    /// Suggested parent folder for new vaults: ByteOracle's private, machine-local data folder
    /// (not ~/Documents, which is commonly cloud-synced, indexed by desktop search and shown in
    /// every file dialog). Linux: ~/.local/share/ByteOracle/vaults, Windows: %LOCALAPPDATA%,
    /// macOS: ~/Library/Application Support. Users can still choose any folder.
    /// </summary>
    public static string DefaultVaultParent { get; } = EnsurePrivate(Path.Combine(DataDirectory, "vaults"));

    private static string Ensure(string path)
    {
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>Creates the folder readable only by the current user (mode 0700 on Linux/macOS).</summary>
    private static string EnsurePrivate(string path)
    {
        Directory.CreateDirectory(path);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return path;
    }
}
