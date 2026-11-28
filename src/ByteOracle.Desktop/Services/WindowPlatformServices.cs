using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace ByteOracle.Desktop.Services;

internal sealed class WindowPlatformServices : IPlatformServices
{
    private TopLevel? _topLevel;

    public void Attach(TopLevel topLevel) => _topLevel = topLevel;

    public async Task<string?> PickFolderAsync(string title, string? startFolder = null)
    {
        if (_topLevel?.StorageProvider is not { CanPickFolder: true } storage)
        {
            return null;
        }

        var start = startFolder is not null && Directory.Exists(startFolder) ? await storage.TryGetFolderFromPathAsync(startFolder) : null;
        var result = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false, SuggestedStartLocation = start });
        return result.Count > 0 ? result[0].TryGetLocalPath() : null;
    }

    public async Task<IReadOnlyList<PickedFile>> PickFilesAsync(string title)
    {
        if (_topLevel?.StorageProvider is not { CanOpen: true } storage)
        {
            return [];
        }

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, AllowMultiple = true });
        return files.Select(f => new PickedFile(f.Name, f.OpenReadAsync)).ToList();
    }

    public async Task<Stream?> SaveFileAsync(string title, string suggestedName)
    {
        if (_topLevel?.StorageProvider is not { CanSave: true } storage)
        {
            return null;
        }

        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions { Title = title, SuggestedFileName = suggestedName, ShowOverwritePrompt = true });
        return file is null ? null : await file.OpenWriteAsync();
    }

    public async Task<bool> OpenWithSystemAsync(string path) =>
        _topLevel?.Launcher is { } launcher && await launcher.LaunchFileInfoAsync(new FileInfo(path));

    public async Task CopySensitiveAsync(string text, TimeSpan clearAfter)
    {
        if (_topLevel?.Clipboard is not { } clipboard)
        {
            return;
        }

        await clipboard.SetTextAsync(text);
        DispatcherTimer.RunOnce(
            async () =>
            {
                if (await clipboard.TryGetTextAsync() == text)
                {
                    await clipboard.ClearAsync();
                }
            },
            clearAfter);
    }
}
