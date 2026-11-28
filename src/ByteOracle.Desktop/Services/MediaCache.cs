using Avalonia.Media.Imaging;
using ByteOracle.Application.Files;
using ByteOracle.Application.Vault;
using Avalonia.Threading;

namespace ByteOracle.Desktop.Services;

/// <summary>
/// Decoded image thumbnails, kept in memory only and dropped when the vault locks.
/// Decrypted bytes never touch the disk: the file is decrypted into a buffer, decoded, and the buffer is zeroed.
/// </summary>
public sealed class MediaCache : IDisposable
{
    /// <summary>Thumbnails are decoded at this width; enough for portraits and gallery tiles on HiDPI screens.</summary>
    public const int ThumbnailWidth = 256;

    private readonly IFileService _files;
    private readonly IVaultService _vault;
    private readonly VideoEngine _video;
    private readonly Dictionary<Guid, Task<Bitmap?>> _thumbnails = [];

    public MediaCache(IFileService files, IVaultService vault, VideoEngine video)
    {
        _files = files;
        _vault = vault;
        _video = video;
        _vault.StateChanged += OnVaultStateChanged;
    }

    public int Count => _thumbnails.Count;

    /// <summary>A small decoded version of an image file, or null if it cannot be decoded.</summary>
    public Task<Bitmap?> GetThumbnailAsync(Guid fileId, bool isVideo = false)
    {
        if (!_thumbnails.TryGetValue(fileId, out var task))
        {
            task = isVideo ? CaptureVideoAsync(fileId) : DecodeAsync(fileId, ThumbnailWidth);
            _thumbnails[fileId] = task;
        }

        return task;
    }

    /// <summary>A full-size decode for the viewer (not cached; the caller disposes it).</summary>
    public Task<Bitmap?> LoadFullAsync(Guid fileId, int maxWidth = 2400) => DecodeAsync(fileId, maxWidth, upscale: false);

    /// <summary>Forgets one file (after it was deleted or replaced).</summary>
    public void Forget(Guid fileId) => _thumbnails.Remove(fileId);

    public void Clear()
    {
        var pending = _thumbnails.Values.ToList();
        _thumbnails.Clear();
        foreach (var task in pending)
        {
            if (task.IsCompletedSuccessfully)
            {
                task.Result?.Dispose();
            }
            else
            {
                _ = task.ContinueWith(t => t.Result?.Dispose(), CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
            }
        }
    }

    public void Dispose()
    {
        _vault.StateChanged -= OnVaultStateChanged;
        Clear();
    }

    /// <summary>Decodes at most <paramref name="width"/> pixels wide; smaller images keep their size unless <paramref name="upscale"/>.</summary>
    private async Task<Bitmap?> DecodeAsync(Guid fileId, int width, bool upscale = true)
    {
        try
        {
            using var buffer = new MemoryStream();
            await _files.ExportAsync(fileId, buffer);
            try
            {
                buffer.Position = 0;
                return await Task.Run(() =>
                {
                    if (upscale)
                    {
                        return Bitmap.DecodeToWidth(buffer, width, BitmapInterpolationMode.MediumQuality);
                    }

                    var original = new Bitmap(buffer);
                    if (original.PixelSize.Width <= width)
                    {
                        return original;
                    }

                    original.Dispose();
                    buffer.Position = 0;
                    return Bitmap.DecodeToWidth(buffer, width, BitmapInterpolationMode.HighQuality);
                });
            }
            finally
            {
                Array.Clear(buffer.GetBuffer());
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Not an image, damaged, deleted, or the vault locked meanwhile.
            return null;
        }
    }

    /// <summary>A still from a video, decoded by VLC in memory (null when VLC cannot play it).</summary>
    private async Task<Bitmap?> CaptureVideoAsync(Guid fileId)
    {
        try
        {
            return await _video.CaptureThumbnailAsync(await _files.OpenReadAsync(fileId), ThumbnailWidth, TimeSpan.FromSeconds(4));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    private void OnVaultStateChanged(object? sender, VaultState state)
    {
        if (state == VaultState.Locked)
        {
            Dispatcher.UIThread.Post(Clear);
        }
    }
}
