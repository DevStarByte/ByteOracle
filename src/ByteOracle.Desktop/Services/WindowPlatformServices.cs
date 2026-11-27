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
