using ByteOracle.Application.Records;
using ByteOracle.Desktop.Localization;
using ByteOracle.Domain.Objects;
using ByteOracle.Editor.Model;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ByteOracle.Desktop.ViewModels.Records;

/// <summary>A category choice; <see cref="Id"/> is null for "no category".</summary>
public sealed record CategoryChoice(Guid? Id, string Name);

public sealed partial class DossierDetailViewModel : RecordDetailViewModel
{
    private readonly IDossierService _dossiers;
    private readonly ITaxonomyService _taxonomy;

    [ObservableProperty]
    private Choice<DossierStatus>? _status;

    [ObservableProperty]
    private CategoryChoice? _category;

    [ObservableProperty]
    private string _newCategoryName = string.Empty;

    public DossierDetailViewModel(DossierDetail detail, IDossierService dossiers, ITaxonomyService taxonomy, IReadOnlyList<CategoryInfo> categories, IReadOnlyList<string> allTags)
        : base(detail.Id, detail.RefCode, detail.CreatedAtUtc, allTags)
    {
        _dossiers = dossiers;
        _taxonomy = taxonomy;
        Statuses = RecordLabels.Statuses();
        Categories = [new CategoryChoice(null, Loc.Get("Record.NoCategory")), .. categories.Select(c => new CategoryChoice(c.Id, c.Name))];

        Title = detail.Title;
        Summary = detail.Summary;
        Status = Statuses.First(s => s.Value == detail.Status);
        Sensitivity = Sensitivities.First(s => s.Value == detail.Sensitivity);
        Category = Categories.FirstOrDefault(c => c.Id == detail.CategoryId) ?? Categories[0];
        Document = Load(detail.ContentJson);
        foreach (var tag in detail.Tags)
        {
            Tags.Add(tag.Name);
        }

        IsPinned = detail.IsPinned;
        IsArchived = detail.IsArchived;
        UpdatedAtUtc = detail.UpdatedAtUtc;
        EndLoading();
    }

    public IReadOnlyList<Choice<DossierStatus>> Statuses { get; }

    public List<CategoryChoice> Categories { get; private set; }

    protected override async Task<DateTime> SaveCoreAsync()
    {
        var saved = await _dossiers.UpdateAsync(Id, new DossierInput(
            Title, Summary, Status?.Value ?? DossierStatus.Open, Sensitivity?.Value ?? Domain.Common.Sensitivity.Internal,
            Category?.Id, [.. Tags], ContentJson(), ContentText()));
        return saved.UpdatedAtUtc;
    }

    protected override string Fingerprint() =>
        string.Join('\u001f', BaseFingerprint(), Status?.Value.ToString() ?? string.Empty, Category?.Id?.ToString() ?? string.Empty);

    partial void OnStatusChanged(Choice<DossierStatus>? oldValue, Choice<DossierStatus>? newValue)
    {
        if (newValue is null && oldValue is not null)
        {
            Status = oldValue;
            return;
        }

        MarkDirty();
    }

    partial void OnCategoryChanged(CategoryChoice? oldValue, CategoryChoice? newValue)
    {
        if (newValue is null && oldValue is not null)
        {
            Category = oldValue;
            return;
        }

        MarkDirty();
    }

    [RelayCommand]
    private async Task CreateCategoryAsync()
    {
        if (string.IsNullOrWhiteSpace(NewCategoryName))
        {
            return;
        }

        try
        {
            var created = await _taxonomy.CreateCategoryAsync(NewCategoryName);
            if (Categories.All(c => c.Id != created.Id))
            {
                Categories = [.. Categories, new CategoryChoice(created.Id, created.Name)];
                OnPropertyChanged(nameof(Categories));
            }

            Category = Categories.First(c => c.Id == created.Id);
            NewCategoryName = string.Empty;
        }
        catch (RecordValidationException ex)
        {
            ErrorMessage = ex.Message;
        }
    }

    internal static EditorDocument Load(string json)
    {
        try
        {
            return EditorDocumentSerializer.Deserialize(json);
        }
        catch (FormatException)
        {
            // Never lose content: show unreadable notes as plain text.
            return new EditorDocument([Block.Paragraph(json)]);
        }
    }
}
