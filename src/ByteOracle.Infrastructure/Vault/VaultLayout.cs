namespace ByteOracle.Infrastructure.Vault;

/// <summary>File names inside a vault folder.</summary>
internal static class VaultLayout
{
    public const string HeaderFile = "vault.header.json";
    public const string HeaderBackupFile = "vault.header.json.bak";
    public const string DatabaseFile = "byteoracle.db";
    public const string FilesDirectory = "files";

    public static string Header(string folder) => Path.Combine(folder, HeaderFile);

    public static string HeaderBackup(string folder) => Path.Combine(folder, HeaderBackupFile);

    public static string Database(string folder) => Path.Combine(folder, DatabaseFile);

    public static string Files(string folder) => Path.Combine(folder, FilesDirectory);
}
