using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using ByteOracle.Application.Records;
using ByteOracle.Application.Relationships;
using ByteOracle.Desktop.Localization;
using ByteOracle.Domain.Common;
using ByteOracle.Editor.Model;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using ByteOracle.Desktop.Services;

namespace ByteOracle.Desktop.ViewModels.Records;

public enum SaveState
{
    Saved,
    Pending,
    Saving,
    Failed,
}

/// <summary>
/// Shared editing behaviour for dossiers and entities: field binding, tag editing, and autosave.
/// Every change schedules a save 800 ms later; <see cref="FlushAsync"/> writes immediately
/// (used when switching records, locking the vault or closing the app).
/// </summary>
public abstract partial class RecordDetailViewModel : ViewModelBase, IDisposable
{
    private readonly DispatcherTimer _debounce;
    private bool _loading = true;
    private string _savedFingerprint = string.Empty;
    private IRelationshipService? _relationships;
    private HashSet<Guid> _syncedMentions = [];
    private bool _dirty;
    private Task _saving = Task.CompletedTask;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string _summary = string.Empty;

    [ObservableProperty]
    private Choice<Sensitivity>? _sensitivity;

    [ObservableProperty]
    private EditorDocument _document = EditorDocument.Empty;

    [ObservableProperty]
    private string _newTag = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SaveLabel))]
    private SaveState _saveState = SaveState.Saved;

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    private bool _isPinned;

    [ObservableProperty]
    private bool _isArchived;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UpdatedLabel))]
    private DateTime _updatedAtUtc;

    protected RecordDetailViewModel(Guid id, string refCode, DateTime createdAtUtc, IReadOnlyList<string> allTags)
    {
        Id = id;
        RefCode = refCode;
        CreatedAtUtc = createdAtUtc;
        AllTags = allTags;
        Sensitivities = RecordLabels.Sensitivities();
        _debounce = Debounce.Create(800, () => FlushAsync());
        Tags.CollectionChanged += (_, _) => MarkDirty();
    }

    [ObservableProperty]
    private ConnectionsViewModel? _connections;

    [ObservableProperty]
    private AttachmentsViewModel? _attachments;

    /// <summary>Raised after a successful save so lists can refresh the row.</summary>
    public event EventHandler? Saved;

    public Guid Id { get; }

    public string RefCode { get; }

    public DateTime CreatedAtUtc { get; }

    public string CreatedLabel => CreatedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    public string UpdatedLabel => UpdatedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    public IReadOnlyList<Choice<Sensitivity>> Sensitivities { get; }

    public ObservableCollection<string> Tags { get; } = [];

    /// <summary>Existing tag names offered as completions.</summary>
    public IReadOnlyList<string> AllTags { get; }

    public string SaveLabel => SaveState switch
    {
        SaveState.Pending => Loc.Get("Record.Unsaved"),
        SaveState.Saving => Loc.Get("Record.Saving"),
        SaveState.Failed => Loc.Get("Record.SaveFailed"),
        _ => Loc.Get("Record.Saved"),
    };

    /// <summary>Call after the initial values are set; from then on edits trigger autosave.</summary>
    protected void EndLoading()
    {
        _savedFingerprint = Fingerprint();
        _loading = false;
    }

    /// <summary>Record lookup for @-mentions in the notes (set together with the connections panel).</summary>
    [ObservableProperty]
    private Editor.View.MentionProvider? _mentionProvider;

    /// <summary>Connects the links panel and enables syncing of @-mentions into "mentioned in" links.</summary>
    public async Task AttachConnectionsAsync(ConnectionsViewModel connections, IRelationshipService relationships, Application.Search.ISearchService search)
    {
        MentionProvider = async (query, cancellationToken) =>
        {
            var hits = await search.SearchAsync(query.Length == 0 ? "*" : query, Application.Search.SearchScope.All, 8, false, cancellationToken);
            return hits
                .Where(h => h.Id != Id)
                .Select(h => new Editor.View.MentionCandidate(
                    h.Id,
                    h.Title,
                    h.RefCode,
                    h.TypeColor is { } c ? Avalonia.Media.Color.Parse(c) : Avalonia.Media.Color.Parse("#00E5FF")))
                .ToList();
        };

        _relationships = relationships;
        _syncedMentions = EditorDocumentSerializer.GetMentions(Document).ToHashSet();
        Connections = connections;
        await connections.LoadAsync();
    }

    /// <summary>All persisted values as one comparable string.</summary>
    protected abstract string Fingerprint();

    /// <summary>Common part of <see cref="Fingerprint"/>.</summary>
    protected string BaseFingerprint() =>
        string.Join('\u001f', Title, Summary, Sensitivity?.Value.ToString() ?? string.Empty, string.Join('\u001e', Tags), ContentJson());

    protected void MarkDirty()
    {
        if (_loading)
        {
            return;
        }

        // Controls sometimes re-assign values while (re)binding. Only a real difference from the
        // last saved state counts as an edit, so opening a record never writes to it.
        if (Fingerprint() == _savedFingerprint)
        {
            _debounce.Stop();
            _dirty = false;
            if (SaveState == SaveState.Pending)
            {
                SaveState = SaveState.Saved;
            }

            return;
        }

        _dirty = true;
        SaveState = SaveState.Pending;
        _debounce.Stop();
        _debounce.Start();
    }

    public async Task FlushAsync()
    {
        _debounce.Stop();
        await _saving;
        if (!_dirty)
        {
            return;
        }

        _dirty = false;
        SaveState = SaveState.Saving;
        _saving = SaveAndReportAsync();
        await _saving;
    }

    public void Dispose()
    {
        _debounce.Stop();
        OnDisposing();
        GC.SuppressFinalize(this);
    }

    /// <summary>Releases subscriptions of derived view models.</summary>
    protected virtual void OnDisposing()
    {
    }

    /// <summary>Persists the current values. Returns the new update time.</summary>
    protected abstract Task<DateTime> SaveCoreAsync();

    protected string ContentJson() => EditorDocumentSerializer.Serialize(Document);

    protected string ContentText() => EditorDocumentSerializer.ToPlainText(Document);

    partial void OnTitleChanged(string value) => MarkDirty();

    partial void OnSummaryChanged(string value) => MarkDirty();

    partial void OnSensitivityChanged(Choice<Sensitivity>? oldValue, Choice<Sensitivity>? newValue)
    {
        if (newValue is null && oldValue is not null)
        {
            Sensitivity = oldValue; // a ComboBox clearing itself during rebinding is not an edit
            return;
        }

        MarkDirty();
    }

    partial void OnDocumentChanged(EditorDocument value) => MarkDirty();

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

    private async Task SyncMentionsAsync()
    {
        if (_relationships is null)
        {
            return;
        }

        var mentions = EditorDocumentSerializer.GetMentions(Document).ToHashSet();
        if (mentions.SetEquals(_syncedMentions))
        {
            return;
        }

        await _relationships.SyncMentionsAsync(Id, mentions);
        _syncedMentions = mentions;
        if (Connections is { } connections)
        {
            await connections.ReloadAsync();
        }
    }

    private async Task SaveAndReportAsync()
    {
        try
        {
            var fingerprint = Fingerprint();
            UpdatedAtUtc = await SaveCoreAsync();
            _savedFingerprint = fingerprint;
            await SyncMentionsAsync();
            ErrorMessage = null;
            SaveState = _dirty ? SaveState.Pending : SaveState.Saved;
            Saved?.Invoke(this, EventArgs.Empty);
        }
        catch (RecordValidationException ex)
        {
            // Keep the edit pending so it is saved once the problem is fixed.
            _dirty = true;
            ErrorMessage = ex.Field == "title" ? Loc.Get("Record.TitleRequired") : ex.Message;
            SaveState = SaveState.Failed;
        }
        catch (Exception ex) when (ex is RecordNotFoundException or InvalidOperationException)
        {
            ErrorMessage = ex.Message;
            SaveState = SaveState.Failed;
        }
        catch (Exception ex) when (ex is System.Data.Common.DbException or IOException or Microsoft.EntityFrameworkCore.DbUpdateException)
        {
            // The vault's database could not be written (changed on disk, removed, damaged or full).
            // Keep the edit pending and say so, instead of taking the app down.
            _dirty = true;
            ErrorMessage = Loc.Get("Record.StorageError");
            SaveState = SaveState.Failed;
        }
    }
}
