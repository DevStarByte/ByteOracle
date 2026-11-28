using System.Collections.ObjectModel;
using ByteOracle.Application.Files;
using ByteOracle.Application.Records;
using ByteOracle.Desktop.Localization;
using ByteOracle.Desktop.Services;
using ByteOracle.Domain.Objects;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ByteOracle.Desktop.ViewModels.Records;

/// <summary>
/// Files attached to one dossier or entity: images and videos as a gallery, other files as a list.
/// For entities, one attached image can be the profile photo.
/// </summary>
public sealed partial class AttachmentsViewModel : ViewModelBase, IMediaOwner, Controls.INoteImages
{
    private readonly Guid _recordId;
    private readonly AttachmentsServices _services;

    [ObservableProperty]
    private bool _isImporting;

    [ObservableProperty]
    private bool _isDropTarget;

    internal AttachmentsViewModel(Guid recordId, bool isEntity, Guid? profileImageId, AttachmentsServices services)
    {
        _recordId = recordId;
        _services = services;
        CanSetProfile = isEntity;
        ProfileImageId = profileImageId;
    }

    /// <summary>Raised after the profile photo changed (set, replaced or removed).</summary>
    public event EventHandler? ProfileImageChanged;

    public ObservableCollection<MediaItem> Media { get; } = [];

    public ObservableCollection<FileRow> Files { get; } = [];

    public bool CanSetProfile { get; }

    public Guid? ProfileImageId { get; private set; }

    public bool HasMedia => Media.Count > 0;

    public bool HasFiles => Files.Count > 0;

    public bool IsEmpty => Media.Count == 0 && Files.Count == 0;

    public int Count => Media.Count + Files.Count;

    public async Task LoadAsync()
    {
        Media.Clear();
        Files.Clear();
        foreach (var item in await _services.Files.ListAsync(new FileQuery(AttachedTo: _recordId, IncludeArchived: true)))
        {
            if (MediaItem.IsMedia(item))
            {
                Media.Add(new MediaItem(item) { IsProfile = item.Id == ProfileImageId, Owner = this });
            }
            else
            {
                Files.Add(new FileRow(item));
            }
        }

        OnPropertyChanged(nameof(HasMedia));
        OnPropertyChanged(nameof(HasFiles));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(Count));
        foreach (var item in Media.ToList())
        {
            item.Thumbnail = await _services.Cache.GetThumbnailAsync(item.Id, item.IsVideo);
        }
    }

    public async Task AttachAsync(IReadOnlyList<PickedFile> picked)
    {
        if (picked.Count == 0)
        {
            return;
        }

        IsImporting = true;
        try
        {
            var imported = await _services.Importer.ImportAsync(picked, _recordId);

            // The first photo attached to a person without one becomes their profile photo.
            if (CanSetProfile && ProfileImageId is null && imported.FirstOrDefault(f => f.Category == FileCategory.Image) is { } first)
            {
                await SetProfileImageAsync(first.Id);
            }

            await LoadAsync();
        }
        finally
        {
            IsImporting = false;
        }
    }

    public async Task SetProfileImageAsync(Guid? fileId)
    {
        if (!CanSetProfile)
        {
            return;
        }

        await _services.Entities.SetProfileImageAsync(_recordId, fileId);
        ProfileImageId = fileId;
        foreach (var item in Media)
        {
            item.IsProfile = item.Id == fileId;
        }

        _services.Notifier.Success(Loc.Get(fileId is null ? "Media.ProfileRemoved" : "Media.ProfileSet"), string.Empty);
        ProfileImageChanged?.Invoke(this, EventArgs.Empty);
    }

    public IEnumerable<MediaItem> NoteImageChoices => Media.Where(m => m.IsImage);

    public async Task<MediaItem?> AttachImageForNotesAsync()
    {
        var picked = await _services.Platform.PickFilesAsync(Loc.Get("Editor.ImageFromFile"));
        if (picked.Count == 0)
        {
            return null;
        }

        IsImporting = true;
        try
        {
            var imported = await _services.Importer.ImportAsync(picked, _recordId);
            await LoadAsync();
            return imported.FirstOrDefault(f => f.Category == FileCategory.Image) is { } image ? Media.FirstOrDefault(m => m.Id == image.Id) : null;
        }
        finally
        {
            IsImporting = false;
        }
    }

    public async Task<Avalonia.Media.IImage?> LoadNoteImageAsync(Guid fileId) => await _services.Cache.LoadFullAsync(fileId, 1600);

    public Task OpenNoteImageAsync(Guid fileId) => Media.Any(m => m.Id == fileId) ? OpenMediaAsync(fileId) : _services.Navigator.OpenAsync(ObjectKind.File, fileId);

    /// <summary>Opens the viewer at a file attached to this record (e.g. the profile photo).</summary>
    public Task OpenMediaAsync(Guid fileId) =>
        Media.FirstOrDefault(m => m.Id == fileId) is { } item ? OpenMediaAsync(item) : Task.CompletedTask;

    [RelayCommand]
    private Task OpenMediaAsync(MediaItem item) => _services.Viewer.OpenAsync([.. Media], item, this);

    [RelayCommand]
    private async Task AddAsync() => await AttachAsync(await _services.Platform.PickFilesAsync(Loc.Get("Attachments.Add")));

    [RelayCommand]
    private Task OpenAsync(FileRow row) => _services.Navigator.OpenAsync(ObjectKind.File, row.Id);

    [RelayCommand]
    private Task ShowInFilesAsync(MediaItem item) => _services.Navigator.OpenAsync(ObjectKind.File, item.Id);

    [RelayCommand]
    private Task SetProfileFromTileAsync(MediaItem item) => item.IsImage ? SetProfileImageAsync(item.Id) : Task.CompletedTask;

    [RelayCommand]
    private Task DetachAsync(FileRow row) => DetachCoreAsync(row.Id);

    [RelayCommand]
    private Task DetachMediaAsync(MediaItem item) => DetachCoreAsync(item.Id);

    private async Task DetachCoreAsync(Guid fileId)
    {
        await _services.Files.DetachAsync(fileId, _recordId);
        if (ProfileImageId == fileId)
        {
            // The service cleared it together with the attachment.
            ProfileImageId = null;
            ProfileImageChanged?.Invoke(this, EventArgs.Empty);
        }

        await LoadAsync();
    }
}

/// <summary>Services shared by all attachment panels.</summary>
public sealed record AttachmentsServices(
    IFileService Files,
    IEntityService Entities,
    FileImporter Importer,
    IPlatformServices Platform,
    RecordNavigator Navigator,
    MediaCache Cache,
    MediaViewerService Viewer,
    INotifier Notifier);

/// <summary>Builds attachment panels for record detail views.</summary>
public sealed class AttachmentsFactory(IFileService files, IEntityService entities, FileImporter importer, IPlatformServices platform, RecordNavigator navigator, MediaCache cache, MediaViewerService viewer, INotifier notifier)
{
    private readonly AttachmentsServices _services = new(files, entities, importer, platform, navigator, cache, viewer, notifier);

    public AttachmentsViewModel Create(Guid recordId) => new(recordId, isEntity: false, profileImageId: null, _services);

    public AttachmentsViewModel CreateForEntity(Guid entityId, Guid? profileImageId) => new(entityId, isEntity: true, profileImageId, _services);
}
