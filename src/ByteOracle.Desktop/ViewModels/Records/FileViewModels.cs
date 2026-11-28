using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using ByteOracle.Application.Files;
using ByteOracle.Application.Records;
using ByteOracle.Application.Relationships;
using ByteOracle.Application.Search;
using ByteOracle.Desktop.Localization;
using ByteOracle.Desktop.Services;
using ByteOracle.Domain.Objects;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ByteOracle.Desktop.ViewModels.Records;

public static class FileLabels
{
    public static string Icon(FileCategory category) => category switch
    {
        FileCategory.Image => "image",
        FileCategory.Video => "film",
        FileCategory.Pdf => "file-text",
        FileCategory.Document => "file-text",
        FileCategory.Text => "file-text",
        _ => "files",
    };

    public static IBrush Brush(FileCategory category) => new SolidColorBrush(Color.Parse(category switch
    {
        FileCategory.Image => "#D55181",
        FileCategory.Video => "#C98500",
        FileCategory.Pdf => "#FF3B55",
        FileCategory.Document => "#3987E5",
        FileCategory.Text => "#8A9AAB",
        _ => "#5F6F82",
    }));

    public static string Category(FileCategory category) => Loc.Get($"Files.Category.{category}");

    public static string Size(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => string.Create(CultureInfo.CurrentCulture, $"{bytes / 1024.0:F1} KB"),
        < 1024L * 1024 * 1024 => string.Create(CultureInfo.CurrentCulture, $"{bytes / (1024.0 * 1024):F1} MB"),
        _ => string.Create(CultureInfo.CurrentCulture, $"{bytes / (1024.0 * 1024 * 1024):F2} GB"),
    };
}

public sealed record FileRow(FileListItem Item)
{
    public Guid Id => Item.Id;

    public string Icon => FileLabels.Icon(Item.Category);

    public IBrush Brush => FileLabels.Brush(Item.Category);

    public string CategoryLabel => FileLabels.Category(Item.Category);

    public string Size => FileLabels.Size(Item.SizeBytes);

    public string Added => RecordLabels.Relative(Item.CreatedAtUtc);

    public bool IsAttached => Item.AttachmentCount > 0;
}

public sealed partial class CategoryFilter(FileCategory? category, string label) : ObservableObject
{
    public FileCategory? Category { get; } = category;

    public string Label { get; } = label;

    public string Icon => Category is { } c ? FileLabels.Icon(c) : "layers";

    public IBrush? Brush => Category is { } c ? FileLabels.Brush(c) : null;

    [ObservableProperty]
    private int _count;

    [ObservableProperty]
    private bool _isSelected;
}

public enum PreviewKind
{
    None,
    Loading,
    Image,
    Pdf,
    Text,
    Video,
}

/// <summary>Detail of one file: editable metadata (autosaved), preview, attachments.</summary>
public sealed partial class FileDetailViewModel : ViewModelBase, IDisposable
{
    private readonly IFileService _files;
    private readonly IFilePreviewService _preview;
    private readonly ISearchService _search;
    private readonly RecordNavigator _navigator;
    private readonly VideoEngine? _video;
    private readonly DispatcherTimer _debounce;
    private readonly DispatcherTimer _attachDebounce;
    private string _savedFingerprint;
    private bool _loading = true;

    [ObservableProperty]
    private string _title;

    [ObservableProperty]
    private string _summary;

    [ObservableProperty]
    private string _newTag = string.Empty;

    [ObservableProperty]
    private SaveState _saveState = SaveState.Saved;

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    private PreviewKind _previewKind = PreviewKind.Loading;

    [ObservableProperty]
    private Bitmap? _previewImage;

    [ObservableProperty]
    private VideoPlayback? _playback;

    [ObservableProperty]
    private bool _playerUnavailable;

    [ObservableProperty]
    private int _pageIndex;

    [ObservableProperty]
    private int _pageCount;

    [ObservableProperty]
    private string _attachQuery = string.Empty;

    public FileDetailViewModel(FileDetail detail, IFileService files, IFilePreviewService preview, ISearchService search, RecordNavigator navigator, IReadOnlyList<string> allTags, VideoEngine? video = null)
    {
        _video = video;
        Detail = detail;
        _files = files;
        _preview = preview;
        _search = search;
        _navigator = navigator;
        AllTags = allTags;
        _title = detail.Title;
        _summary = detail.Summary;
        foreach (var tag in detail.Tags)
        {
            Tags.Add(tag.Name);
        }

        foreach (var record in detail.AttachedTo)
        {
            AttachedTo.Add(new LinkedRecord(record));
        }

        _savedFingerprint = Fingerprint();
        _debounce = Debounce.Create(800, () => FlushAsync());
        _attachDebounce = Debounce.Create(170, () => SearchAttachTargetsAsync());
        Tags.CollectionChanged += (_, _) => MarkDirty();
        _loading = false;
    }

    public event EventHandler? Saved;

    public FileDetail Detail { get; private set; }

    public ObservableCollection<string> Tags { get; } = [];

    public IReadOnlyList<string> AllTags { get; }

    public ObservableCollection<LinkedRecord> AttachedTo { get; } = [];

    public ObservableCollection<LinkCandidate> AttachCandidates { get; } = [];

    public string Icon => FileLabels.Icon(Detail.Category);

    public IBrush Brush => FileLabels.Brush(Detail.Category);

    public string CategoryLabel => FileLabels.Category(Detail.Category);

    public string Size => FileLabels.Size(Detail.SizeBytes);

    public string Added => Detail.CreatedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    public string TextInfo => Detail.TextLength > 0 ? Loc.Format("Files.TextIndexed", Detail.TextLength.ToString("N0", CultureInfo.CurrentCulture)) : Loc.Get("Files.NoText");

    public string PageLabel => Loc.Format("Files.Page", PageIndex + 1, PageCount);

    public bool IsImage => PreviewKind == PreviewKind.Image;

    public bool IsPdf => PreviewKind == PreviewKind.Pdf;

    public bool IsText => PreviewKind == PreviewKind.Text;

    public bool IsLoadingPreview => PreviewKind == PreviewKind.Loading;

    public bool HasNoPreview => PreviewKind == PreviewKind.None;

    public bool IsVideo => PreviewKind == PreviewKind.Video;

    public bool HasImage => IsImage || IsPdf;

    public bool IsNotAttached => AttachedTo.Count == 0;

    public string SaveLabel => SaveState switch
    {
        SaveState.Pending => Loc.Get("Record.Unsaved"),
        SaveState.Saving => Loc.Get("Record.Saving"),
        SaveState.Failed => Loc.Get("Record.SaveFailed"),
        _ => Loc.Get("Record.Saved"),
    };

    public async Task LoadPreviewAsync()
    {
        try
        {
            switch (Detail.Category)
            {
                case FileCategory.Image:
                    using (var buffer = new MemoryStream())
                    {
                        await _files.ExportAsync(Detail.Id, buffer);
                        buffer.Position = 0;
                        PreviewImage = Bitmap.DecodeToWidth(buffer, 1400);
                        Array.Clear(buffer.GetBuffer());
                    }

                    PreviewKind = PreviewKind.Image;
                    break;
                case FileCategory.Pdf:
                    await ShowPageAsync(0);
                    break;
                case FileCategory.Video when _video is not null:
                    // Prepared paused; playback starts when the user presses play.
                    Playback = _video.Create(await _files.OpenReadAsync(Detail.Id));
                    PlayerUnavailable = Playback is null;
                    PreviewKind = Playback is null ? PreviewKind.None : PreviewKind.Video;
                    break;
                default:
                    PreviewKind = Detail.TextPreview.Length > 0 ? PreviewKind.Text : PreviewKind.None;
                    break;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Damaged or unsupported content: show metadata only.
            PreviewKind = Detail.TextPreview.Length > 0 ? PreviewKind.Text : PreviewKind.None;
        }
    }

    public async Task FlushAsync()
    {
        _debounce.Stop();
        if (Fingerprint() == _savedFingerprint)
        {
            SaveState = SaveState.Saved;
            return;
        }

        SaveState = SaveState.Saving;
        try
        {
            var fingerprint = Fingerprint();
            Detail = await _files.UpdateAsync(Detail.Id, Title, Summary, [.. Tags]);
            _savedFingerprint = fingerprint;
            SaveState = Fingerprint() == _savedFingerprint ? SaveState.Saved : SaveState.Pending;
            ErrorMessage = null;
            Saved?.Invoke(this, EventArgs.Empty);
        }
        catch (RecordValidationException ex)
        {
            ErrorMessage = ex.Field == "title" ? Loc.Get("Record.TitleRequired") : ex.Message;
            SaveState = SaveState.Failed;
        }
        catch (Exception ex) when (ex is System.Data.Common.DbException or IOException or Microsoft.EntityFrameworkCore.DbUpdateException)
        {
            ErrorMessage = Loc.Get("Record.StorageError");
            SaveState = SaveState.Failed;
        }
    }

    public void Dispose()
    {
        _debounce.Stop();
        _attachDebounce.Stop();
        PreviewImage?.Dispose();
        PreviewImage = null;
        Playback?.Dispose();
        Playback = null;
    }

    partial void OnTitleChanged(string value) => MarkDirty();

    partial void OnSummaryChanged(string value) => MarkDirty();

    partial void OnSaveStateChanged(SaveState value) => OnPropertyChanged(nameof(SaveLabel));

    partial void OnPreviewKindChanged(PreviewKind value)
    {
        OnPropertyChanged(nameof(IsImage));
        OnPropertyChanged(nameof(IsPdf));
        OnPropertyChanged(nameof(IsText));
        OnPropertyChanged(nameof(IsLoadingPreview));
        OnPropertyChanged(nameof(HasNoPreview));
        OnPropertyChanged(nameof(HasImage));
        OnPropertyChanged(nameof(IsVideo));
    }

    partial void OnPageIndexChanged(int value) => OnPropertyChanged(nameof(PageLabel));

    partial void OnPageCountChanged(int value) => OnPropertyChanged(nameof(PageLabel));

    partial void OnAttachQueryChanged(string value)
    {
        _attachDebounce.Stop();
        _attachDebounce.Start();
    }

    [RelayCommand]
    private Task NextPageAsync() => PageIndex + 1 < PageCount ? ShowPageAsync(PageIndex + 1) : Task.CompletedTask;

    [RelayCommand]
    private Task PreviousPageAsync() => PageIndex > 0 ? ShowPageAsync(PageIndex - 1) : Task.CompletedTask;

    [RelayCommand]
    private void AddTag()
    {
        var tag = NewTag.Trim();
        if (tag.Length > 0 && !Tags.Any(t => string.Equals(t, tag, StringComparison.OrdinalIgnoreCase)))
        {
            Tags.Add(tag);
        }

        NewTag = string.Empty;
    }

    [RelayCommand]
    private void RemoveTag(string tag) => Tags.Remove(tag);

    [RelayCommand]
    private async Task AttachAsync(LinkCandidate candidate)
    {
        await _files.AttachAsync(Detail.Id, candidate.Hit.Id);
        await ReloadAttachmentsAsync();
        AttachQuery = string.Empty;
        AttachCandidates.Clear();
        Saved?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private async Task DetachAsync(LinkedRecord record)
    {
        await _files.DetachAsync(Detail.Id, record.Ref.Id);
        await ReloadAttachmentsAsync();
        Saved?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private Task OpenRecordAsync(LinkedRecord record) => _navigator.OpenAsync(record.Ref.Kind, record.Ref.Id);

    private async Task ShowPageAsync(int index)
    {
        var page = await _preview.RenderPdfPageAsync(Detail.Id, index, 1100);
        if (page is null)
        {
            PreviewKind = Detail.TextPreview.Length > 0 ? PreviewKind.Text : PreviewKind.None;
            return;
        }

        var bitmap = new WriteableBitmap(new PixelSize(page.Width, page.Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using (var target = bitmap.Lock())
        {
            for (var y = 0; y < page.Height; y++)
            {
                System.Runtime.InteropServices.Marshal.Copy(page.Bgra, y * page.Width * 4, target.Address + (y * target.RowBytes), page.Width * 4);
            }
        }

        Array.Clear(page.Bgra);
        var previous = PreviewImage;
        PreviewImage = bitmap;
        previous?.Dispose();
        PageIndex = page.PageIndex;
        PageCount = page.PageCount;
        PreviewKind = PreviewKind.Pdf;
    }

    private async Task ReloadAttachmentsAsync()
    {
        if (await _files.GetAsync(Detail.Id) is not { } fresh)
        {
            return;
        }

        Detail = fresh;
        AttachedTo.Clear();
        foreach (var record in fresh.AttachedTo)
        {
            AttachedTo.Add(new LinkedRecord(record));
        }

        OnPropertyChanged(nameof(IsNotAttached));
    }

    private async Task SearchAttachTargetsAsync()
    {
        AttachCandidates.Clear();
        if (AttachQuery.Trim().Length == 0)
        {
            return;
        }

        var attached = AttachedTo.Select(a => a.Ref.Id).ToHashSet();
        foreach (var hit in await _search.SearchAsync(AttachQuery, SearchScope.All, 8))
        {
            if (hit.Kind != ObjectKind.File && !attached.Contains(hit.Id))
            {
                AttachCandidates.Add(new LinkCandidate(hit));
            }
        }
    }

    private void MarkDirty()
    {
        if (_loading)
        {
            return;
        }

        if (Fingerprint() == _savedFingerprint)
        {
            _debounce.Stop();
            SaveState = SaveState.Saved;
            return;
        }

        SaveState = SaveState.Pending;
        _debounce.Stop();
        _debounce.Start();
    }

    private string Fingerprint() => string.Join('\u001f', Title, Summary, string.Join('\u001e', Tags));
}

/// <summary>A record a file is attached to.</summary>
public sealed record LinkedRecord(RecordRef Ref)
{
    private static readonly IBrush Signal = new SolidColorBrush(Color.Parse("#00E5FF"));

    public string Icon => Ref.Kind == ObjectKind.Dossier ? "folder-open" : Ref.TypeIcon ?? "user";

    public IBrush IconBrush => Ref.TypeColor is { } c ? new SolidColorBrush(Color.Parse(c)) : Signal;
}

/// <summary>Documents page: encrypted file library with filters, previews and attachments.</summary>
public sealed partial class DocumentsViewModel : PageViewModel, IDisposable
{
    private readonly IFileService _files;
    private readonly IFilePreviewService _preview;
    private readonly ISearchService _search;
    private readonly ITaxonomyService _taxonomy;
    private readonly RecordNavigator _navigator;
    private readonly FileImporter _importer;
    private readonly TempFiles _temp;
    private readonly IPlatformServices _platform;
    private readonly DialogService _dialogs;
    private readonly INotifier _notifier;
    private readonly EditSessions _sessions;
    private readonly VideoEngine _video;
    private readonly DispatcherTimer _filterDebounce;
    private bool _suppressSelection;

    [ObservableProperty]
    private FileRow? _selectedRow;

    [ObservableProperty]
    private FileDetailViewModel? _detail;

    [ObservableProperty]
    private string _filterText = string.Empty;

    [ObservableProperty]
    private bool _showArchived;

    [ObservableProperty]
    private CategoryFilter? _activeFilter;

    [ObservableProperty]
    private bool _isImporting;

    [ObservableProperty]
    private bool _isDropTarget;

    public DocumentsViewModel(
        IFileService files, IFilePreviewService preview, ISearchService search, ITaxonomyService taxonomy, RecordNavigator navigator,
        FileImporter importer, TempFiles temp, IPlatformServices platform, DialogService dialogs, INotifier notifier, EditSessions sessions, VideoEngine video)
    {
        _video = video;
        _files = files;
        _preview = preview;
        _search = search;
        _taxonomy = taxonomy;
        _navigator = navigator;
        _importer = importer;
        _temp = temp;
        _platform = platform;
        _dialogs = dialogs;
        _notifier = notifier;
        _sessions = sessions;
        _filterDebounce = Debounce.Create(220, () => ReloadAsync());
        _sessions.Register(FlushAsync);
    }

    public ObservableCollection<FileRow> Rows { get; } = [];

    public ObservableCollection<CategoryFilter> Filters { get; } = [];

    public bool IsEmpty => Rows.Count == 0 && !IsImporting;

    public bool HasNoSelection => Detail is null;

    public override async Task ActivateAsync()
    {
        if (Filters.Count == 0)
        {
            Filters.Add(new CategoryFilter(null, Loc.Get("Dossiers.All")) { IsSelected = true });
            foreach (var category in Enum.GetValues<FileCategory>())
            {
                Filters.Add(new CategoryFilter(category, FileLabels.Category(category)));
            }

            ActiveFilter = Filters[0];
        }

        await ReloadAsync();
    }

    public async Task OpenAsync(Guid id)
    {
        if (Filters.Count == 0)
        {
            await ActivateAsync();
        }

        if (Rows.All(r => r.Id != id))
        {
            ShowArchived = ShowArchived || (await _files.GetAsync(id))?.IsArchived == true;
            FilterText = string.Empty;
            await SelectFilterAsync(Filters[0]);
        }

        _suppressSelection = true;
        SelectedRow = Rows.FirstOrDefault(r => r.Id == id);
        _suppressSelection = false;
        await LoadDetailAsync(id);
    }

    /// <summary>Imports files chosen in a picker or dropped onto the page.</summary>
    public async Task ImportFilesAsync(IReadOnlyList<PickedFile> picked)
    {
        if (picked.Count == 0)
        {
            return;
        }

        IsImporting = true;
        try
        {
            var imported = await _importer.ImportAsync(picked);
            await ReloadAsync();
            if (imported.Count == 1)
            {
                await OpenAsync(imported[0].Id);
            }
        }
        finally
        {
            IsImporting = false;
            OnPropertyChanged(nameof(IsEmpty));
        }
    }

    public Task FlushAsync() => Detail?.FlushAsync() ?? Task.CompletedTask;

    public void Dispose()
    {
        _sessions.Unregister(FlushAsync);
        _filterDebounce.Stop();
        Detail?.Dispose();
    }

    partial void OnFilterTextChanged(string value)
    {
        _filterDebounce.Stop();
        _filterDebounce.Start();
    }

    partial void OnShowArchivedChanged(bool value) => _ = ReloadAsync();

    partial void OnSelectedRowChanged(FileRow? value)
    {
        if (!_suppressSelection && value is not null)
        {
            _ = LoadDetailAsync(value.Id);
        }
    }

    partial void OnDetailChanged(FileDetailViewModel? value) => OnPropertyChanged(nameof(HasNoSelection));

    [RelayCommand]
    private async Task ImportAsync() => await ImportFilesAsync(await _platform.PickFilesAsync(Loc.Get("Files.Add")));

    [RelayCommand]
    private async Task SelectFilterAsync(CategoryFilter filter)
    {
        if (ActiveFilter is not null)
        {
            ActiveFilter.IsSelected = false;
        }

        ActiveFilter = filter;
        filter.IsSelected = true;
        await ReloadAsync();
    }

    /// <summary>Writes a decrypted copy to the private temp folder and opens it with the system app.</summary>
    [RelayCommand]
    private async Task OpenExternallyAsync()
    {
        if (Detail is not { } detail)
        {
            return;
        }

        var path = _temp.CreatePath(detail.Detail.OriginalName);
        await using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            await _files.ExportAsync(detail.Detail.Id, output);
        }

        TempFiles.RestrictFile(path);
        if (await _platform.OpenWithSystemAsync(path))
        {
            _notifier.Info(Loc.Get("Files.OpenedTitle"), Loc.Get("Files.OpenedBody"));
        }
        else
        {
            _notifier.Error(Loc.Get("Files.OpenFailed"), detail.Detail.OriginalName);
        }
    }

    [RelayCommand]
    private async Task ExportAsync()
    {
        if (Detail is not { } detail)
        {
            return;
        }

        await using var output = await _platform.SaveFileAsync(Loc.Get("Files.Export"), detail.Detail.OriginalName);
        if (output is null)
        {
            return;
        }

        await _files.ExportAsync(detail.Detail.Id, output);
        _notifier.Success(Loc.Get("Files.Exported"), detail.Detail.OriginalName);
    }

    [RelayCommand]
    private async Task ToggleArchiveAsync()
    {
        if (Detail is not { } detail)
        {
            return;
        }

        var archive = !detail.Detail.IsArchived;
        await _files.SetArchivedAsync(detail.Detail.Id, archive);
        _notifier.Info(Loc.Get(archive ? "Record.ArchivedToast" : "Record.RestoredToast"), detail.Title);
        if (archive && !ShowArchived)
        {
            ClearDetail();
        }
        else
        {
            await LoadDetailAsync(detail.Detail.Id);
        }

        await ReloadAsync();
    }

    [RelayCommand]
    private async Task DeleteAsync()
    {
        if (Detail is not { } detail)
        {
            return;
        }

        var confirmed = await _dialogs.ConfirmAsync(
            Loc.Get("Files.DeleteTitle"),
            Loc.Format("Files.DeleteMessage", detail.Title, detail.Detail.RefCode),
            Loc.Get("Record.Delete"),
            isDanger: true);
        if (!confirmed)
        {
            return;
        }

        await _files.DeleteAsync(detail.Detail.Id);
        _notifier.Info(Loc.Get("Record.DeletedToast"), detail.Title);
        ClearDetail();
        await ReloadAsync();
    }

    private async Task ReloadAsync()
    {
        var all = await _files.ListAsync(new FileQuery(FilterText, IncludeArchived: ShowArchived));
        foreach (var filter in Filters)
        {
            filter.Count = filter.Category is null ? all.Count : all.Count(f => f.Category == filter.Category);
        }

        var category = ActiveFilter?.Category;
        var selected = Detail?.Detail.Id;
        _suppressSelection = true;
        Rows.Clear();
        foreach (var item in all.Where(f => category is null || f.Category == category))
        {
            Rows.Add(new FileRow(item));
        }

        SelectedRow = Rows.FirstOrDefault(r => r.Id == selected);
        _suppressSelection = false;
        OnPropertyChanged(nameof(IsEmpty));
    }

    private async Task LoadDetailAsync(Guid id)
    {
        await FlushAsync();
        var detail = await _files.GetAsync(id);
        if (detail is null)
        {
            ClearDetail();
            return;
        }

        var tags = (await _taxonomy.ListTagsAsync()).Select(t => t.Name).ToList();
        Detail?.Dispose();
        var vm = new FileDetailViewModel(detail, _files, _preview, _search, _navigator, tags, _video);
        vm.Saved += async (_, _) => await ReloadAsync();
        Detail = vm;
        await vm.LoadPreviewAsync();
    }

    private void ClearDetail()
    {
        Detail?.Dispose();
        Detail = null;
        _suppressSelection = true;
        SelectedRow = null;
        _suppressSelection = false;
    }
}
