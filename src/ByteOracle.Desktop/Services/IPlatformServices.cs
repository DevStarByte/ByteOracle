namespace ByteOracle.Desktop.Services;

/// <summary>OS integration that needs a window (pickers, clipboard). Implemented by the main window.</summary>
public interface IPlatformServices
{
    /// <summary>Folder picker that opens in <paramref name="startFolder"/> when it exists.</summary>
    Task<string?> PickFolderAsync(string title, string? startFolder = null);

    /// <summary>Copies text and clears it again after <paramref name="clearAfter"/> if the clipboard still holds it.</summary>
    Task CopySensitiveAsync(string text, TimeSpan clearAfter);
}
