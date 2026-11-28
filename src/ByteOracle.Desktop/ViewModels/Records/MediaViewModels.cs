using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using ByteOracle.Application.Files;
using ByteOracle.Desktop.Services;
using ByteOracle.Domain.Objects;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ByteOracle.Desktop.ViewModels.Records;

/// <summary>An image or video shown as a tile in a gallery and in the media viewer.</summary>
public sealed partial class MediaItem(FileListItem file) : ObservableObject
{
    [ObservableProperty]
    private Bitmap? _thumbnail;

    [ObservableProperty]
    private bool _isProfile;

    /// <summary>Shown in the viewer right now (filmstrip highlight).</summary>
    [ObservableProperty]
    private bool _isCurrent;

    public FileListItem File { get; } = file;

    public Guid Id => File.Id;

    public string Title => File.Title;

    public bool IsVideo => File.Category == FileCategory.Video;

    public bool IsImage => File.Category == FileCategory.Image;

    public IBrush Brush => FileLabels.Brush(File.Category);

    public string Icon => FileLabels.Icon(File.Category);

    /// <summary>The attachments panel showing this tile (for its context menu).</summary>
    public AttachmentsViewModel? Owner { get; init; }

    public bool CanBeProfile => IsImage && Owner?.CanSetProfile == true;

    public static bool IsMedia(FileListItem file) => file.Category is FileCategory.Image or FileCategory.Video;
}

/// <summary>The record whose media is being viewed; entities can choose a profile photo.</summary>
public interface IMediaOwner
{
    bool CanSetProfile { get; }

    Guid? ProfileImageId { get; }

    Task SetProfileImageAsync(Guid? fileId);
}

/// <summary>Full-window viewer for a set of images and videos, with previous/next and the in-app video player.</summary>
public sealed partial class MediaViewerViewModel : ObservableObject, IDisposable
{
    private readonly MediaCache _cache;
    private readonly IFileService _files;
    private readonly VideoEngine _video;
    private readonly RecordNavigator _navigator;
    private readonly IMediaOwner? _owner;
    private readonly Action _close;
    private int _loadVersion;
    private bool _disposed;

    [ObservableProperty]
    private int _index;

    [ObservableProperty]
    private Bitmap? _image;

    [ObservableProperty]
    private VideoPlayback? _playback;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _hasError;

    [ObservableProperty]
    private bool _playerUnavailable;

    public MediaViewerViewModel(IReadOnlyList<MediaItem> items, int index, IMediaOwner? owner, MediaCache cache, IFileService files, VideoEngine video, RecordNavigator navigator, Action close)
    {
        Items = new ObservableCollection<MediaItem>(items);
        _owner = owner;
        _cache = cache;
        _files = files;
        _video = video;
        _navigator = navigator;
        _close = close;
        _index = Math.Clamp(index, 0, Math.Max(0, items.Count - 1));
    }

    public ObservableCollection<MediaItem> Items { get; }

    public MediaItem? Current => Index >= 0 && Index < Items.Count ? Items[Index] : null;

    public string Counter => string.Create(CultureInfo.InvariantCulture, $"{Index + 1} / {Items.Count}");

    public bool HasMany => Items.Count > 1;

    public bool IsImage => Current?.IsImage == true;

    public bool IsVideo => Current?.IsVideo == true;

    public bool ShowImage => IsImage && Image is not null;

    public bool ShowVideo => IsVideo && Playback is not null;

    public bool CanSetProfile => _owner?.CanSetProfile == true && IsImage && Current?.IsProfile == false;

    public bool CanRemoveProfile => _owner?.CanSetProfile == true && Current?.IsProfile == true;

    public string Subtitle => Current is { } c
        ? $"{FileLabels.Category(c.File.Category)}  ·  {FileLabels.Size(c.File.SizeBytes)}  ·  {c.File.RefCode}"
        : string.Empty;

    public Task LoadAsync() => ShowAsync(Index);

    public void Dispose()
    {
        _disposed = true;
        _loadVersion++;
        ReleaseCurrent();
    }

    /// <summary>Space in the viewer: toggles video playback.</summary>
    public void TogglePlay() => Playback?.TogglePlayCommand.Execute(null);

    public void ToggleMute() => Playback?.ToggleMuteCommand.Execute(null);

    [RelayCommand]
    private Task NextAsync() => Items.Count > 1 ? ShowAsync((Index + 1) % Items.Count) : Task.CompletedTask;

    [RelayCommand]
    private Task PreviousAsync() => Items.Count > 1 ? ShowAsync((Index - 1 + Items.Count) % Items.Count) : Task.CompletedTask;

    [RelayCommand]
    private Task SelectAsync(MediaItem item) => ShowAsync(Items.IndexOf(item));

    [RelayCommand]
    private void Close() => _close();

    [RelayCommand]
    private async Task SetProfileAsync()
    {
        if (_owner is null || Current is not { IsImage: true } item)
        {
            return;
        }

        await _owner.SetProfileImageAsync(item.Id);
        SyncProfileFlags();
    }

    [RelayCommand]
    private async Task RemoveProfileAsync()
    {
        if (_owner is null)
        {
            return;
        }

        await _owner.SetProfileImageAsync(null);
        SyncProfileFlags();
    }

    [RelayCommand]
    private async Task ShowInFilesAsync()
    {
        if (Current is not { } item)
        {
            return;
        }

        _close();
        await _navigator.OpenAsync(ObjectKind.File, item.Id);
    }

    private void SyncProfileFlags()
    {
        foreach (var item in Items)
        {
            item.IsProfile = item.Id == _owner?.ProfileImageId;
        }

        OnPropertyChanged(nameof(CanSetProfile));
        OnPropertyChanged(nameof(CanRemoveProfile));
    }

    private async Task ShowAsync(int index)
    {
        if (_disposed || index < 0 || index >= Items.Count)
        {
            return;
        }

        var version = ++_loadVersion;
        ReleaseCurrent();
        Index = index;
        foreach (var other in Items)
        {
            other.IsCurrent = ReferenceEquals(other, Items[index]);
        }

        HasError = false;
        PlayerUnavailable = false;
        IsLoading = true;
        RaiseCurrent();
        var item = Items[index];
        try
        {
            if (item.IsVideo)
            {
                var stream = await _files.OpenReadAsync(item.Id);
                if (version != _loadVersion)
                {
                    await stream.DisposeAsync();
                    return;
                }

                var playback = _video.Create(stream);
                PlayerUnavailable = playback is null;
                Playback = playback;
                playback?.Play();
            }
            else
            {
                var image = await _cache.LoadFullAsync(item.Id);
                if (version != _loadVersion)
                {
                    image?.Dispose();
                    return;
                }

                Image = image;
                HasError = image is null;
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or Application.Records.RecordNotFoundException)
        {
            if (version == _loadVersion)
            {
                HasError = true;
            }
        }
        finally
        {
            if (version == _loadVersion)
            {
                IsLoading = false;
                RaiseCurrent();
            }
        }
    }

    private void ReleaseCurrent()
    {
        var image = Image;
        Image = null;
        image?.Dispose();
        var playback = Playback;
        Playback = null;
        playback?.Dispose();
    }

    private void RaiseCurrent()
    {
        OnPropertyChanged(nameof(Current));
        OnPropertyChanged(nameof(Counter));
        OnPropertyChanged(nameof(IsImage));
        OnPropertyChanged(nameof(IsVideo));
        OnPropertyChanged(nameof(ShowImage));
        OnPropertyChanged(nameof(ShowVideo));
        OnPropertyChanged(nameof(CanSetProfile));
        OnPropertyChanged(nameof(CanRemoveProfile));
        OnPropertyChanged(nameof(Subtitle));
    }
}
