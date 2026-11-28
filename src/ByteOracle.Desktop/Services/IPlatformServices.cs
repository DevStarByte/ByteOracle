namespace ByteOracle.Desktop.Services;

/// <summary>A file chosen by the user (picker or drag and drop), opened only when imported.</summary>
public sealed record PickedFile(string Name, Func<Task<Stream>> OpenReadAsync);

/// <summary>OS integration that needs a window (pickers, clipboard). Implemented by the main window.</summary>
public interface IPlatformServices
{
    /// <summary>Folder picker that opens in <paramref name="startFolder"/> when it exists.</summary>
    Task<string?> PickFolderAsync(string title, string? startFolder = null);

    /// <summary>Copies text and clears it again after <paramref name="clearAfter"/> if the clipboard still holds it.</summary>
    Task CopySensitiveAsync(string text, TimeSpan clearAfter);

    /// <summary>Lets the user choose one or more files to import.</summary>
    Task<IReadOnlyList<PickedFile>> PickFilesAsync(string title) => Task.FromResult<IReadOnlyList<PickedFile>>([]);

    /// <summary>Asks where to save a file; returns a writable stream, or null if cancelled.</summary>
    Task<Stream?> SaveFileAsync(string title, string suggestedName) => Task.FromResult<Stream?>(null);

    /// <summary>Opens a local file with the operating system's default application.</summary>
    Task<bool> OpenWithSystemAsync(string path) => Task.FromResult(false);
}
