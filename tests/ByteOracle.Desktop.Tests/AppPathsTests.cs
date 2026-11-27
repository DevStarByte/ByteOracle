using ByteOracle.Desktop.Services;

namespace ByteOracle.Desktop.Tests;

public sealed class AppPathsTests
{
    [Fact]
    public void New_vaults_default_to_the_private_data_folder()
    {
        Assert.Equal(Path.Combine(AppPaths.DataDirectory, "vaults"), AppPaths.DefaultVaultParent);
        Assert.True(Directory.Exists(AppPaths.DefaultVaultParent));
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        Assert.False(!string.IsNullOrEmpty(documents) && AppPaths.DefaultVaultParent.StartsWith(documents, StringComparison.Ordinal));
    }

    [Fact]
    public void Vault_parent_is_accessible_only_to_the_user()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var mode = File.GetUnixFileMode(AppPaths.DefaultVaultParent);
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, mode);
    }
}
