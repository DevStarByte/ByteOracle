using System.Collections.ObjectModel;
using ByteOracle.Application.Files;
using ByteOracle.Desktop.Localization;
using ByteOracle.Desktop.Services;
using ByteOracle.Domain.Objects;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ByteOracle.Desktop.ViewModels.Records;

/// <summary>Files attached to one dossier or entity.</summary>
public sealed partial class AttachmentsViewModel(Guid recordId, IFileService files, FileImporter importer, IPlatformServices platform, RecordNavigator navigator) : ViewModelBase
{
    [ObservableProperty]
    private bool _isImporting;

    [ObservableProperty]
    private bool _isDropTarget;

    public ObservableCollection<FileRow> Files { get; } = [];

    public bool IsEmpty => Files.Count == 0;

    public int Count => Files.Count;

    public async Task LoadAsync()
    {
        Files.Clear();
        foreach (var item in await files.ListAsync(new FileQuery(AttachedTo: recordId, IncludeArchived: true)))
        {
            Files.Add(new FileRow(item));
        }

        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(Count));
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
            await importer.ImportAsync(picked, recordId);
            await LoadAsync();
        }
        finally
        {
            IsImporting = false;
        }
    }

    [RelayCommand]
    private async Task AddAsync() => await AttachAsync(await platform.PickFilesAsync(Loc.Get("Attachments.Add")));

    [RelayCommand]
    private Task OpenAsync(FileRow row) => navigator.OpenAsync(ObjectKind.File, row.Id);

    [RelayCommand]
    private async Task DetachAsync(FileRow row)
    {
        await files.DetachAsync(row.Id, recordId);
        await LoadAsync();
    }
}

/// <summary>Builds attachment panels for record detail views.</summary>
public sealed class AttachmentsFactory(IFileService files, FileImporter importer, IPlatformServices platform, RecordNavigator navigator)
{
    public AttachmentsViewModel Create(Guid recordId) => new(recordId, files, importer, platform, navigator);
}
