using Avalonia.Threading;
using ByteOracle.Application.Files;
using ByteOracle.Application.Vault;
using ByteOracle.Desktop.ViewModels.Records;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ByteOracle.Desktop.Services;

/// <summary>Opens the full-window media viewer from anywhere; closes it (and stops playback) when the vault locks.</summary>
public sealed partial class MediaViewerService : ObservableObject, IDisposable
{
    private readonly MediaCache _cache;
    private readonly IFileService _files;
    private readonly VideoEngine _video;
    private readonly RecordNavigator _navigator;
    private readonly IVaultService _vault;

    [ObservableProperty]
    private MediaViewerViewModel? _current;

    public MediaViewerService(MediaCache cache, IFileService files, VideoEngine video, RecordNavigator navigator, IVaultService vault)
    {
        _cache = cache;
        _files = files;
        _video = video;
        _navigator = navigator;
        _vault = vault;
        _vault.StateChanged += OnVaultStateChanged;
    }

    public bool IsOpen => Current is not null;

    public async Task OpenAsync(IReadOnlyList<MediaItem> items, MediaItem start, IMediaOwner? owner = null)
    {
        if (items.Count == 0)
        {
            return;
        }

        Close();
        var index = Math.Max(0, items.ToList().IndexOf(start));
        var viewer = new MediaViewerViewModel(items, index, owner, _cache, _files, _video, _navigator, Close);
        foreach (var item in viewer.Items.Where(i => i.Thumbnail is null))
        {
            item.Thumbnail = await _cache.GetThumbnailAsync(item.Id, item.IsVideo);
        }

        Current = viewer;
        await viewer.LoadAsync();
    }

    public void Close()
    {
        var viewer = Current;
        Current = null;
        viewer?.Dispose();
    }

    public void Dispose()
    {
        _vault.StateChanged -= OnVaultStateChanged;
        Close();
    }

    partial void OnCurrentChanged(MediaViewerViewModel? value) => OnPropertyChanged(nameof(IsOpen));

    private void OnVaultStateChanged(object? sender, VaultState state)
    {
        if (state == VaultState.Locked)
        {
            Dispatcher.UIThread.Post(Close);
        }
    }
}
