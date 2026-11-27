namespace ByteOracle.Desktop.Services;

/// <summary>OS integration that needs a window (pickers, clipboard). Implemented by the main window.</summary>
public interface IPlatformServices
{
    Task<string?> PickFolderAsync(string title);

    /// <summary>Copies text and clears it again after <paramref name="clearAfter"/> if the clipboard still holds it.</summary>
    Task CopySensitiveAsync(string text, TimeSpan clearAfter);
}
