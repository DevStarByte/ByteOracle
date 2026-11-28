using Avalonia.Media;
using Avalonia.Media.Imaging;
using ByteOracle.Application.Records;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ByteOracle.Desktop.ViewModels.Records;

/// <summary>An entity type with its localized label and validated color.</summary>
public sealed record TypeChoice(EntityTypeInfo Info, string Label, IBrush Brush)
{
    public Guid Id => Info.Id;

    public string Icon => Info.Icon;

    public static TypeChoice From(EntityTypeInfo info) =>
        new(info, RecordLabels.EntityType(info.Key, info.Label), new SolidColorBrush(Color.Parse(info.Color)));
}

public sealed partial class EntityDetailViewModel : RecordDetailViewModel
{
    private readonly IEntityService _entities;

    [ObservableProperty]
    private TypeChoice? _type;

    /// <summary>Decoded profile photo (owned by the media cache), or null.</summary>
    [ObservableProperty]
    private Bitmap? _portrait;

    public EntityDetailViewModel(EntityDetail detail, IEntityService entities, IReadOnlyList<TypeChoice> types, IReadOnlyList<string> allTags)
        : base(detail.Id, detail.RefCode, detail.CreatedAtUtc, allTags)
    {
        _entities = entities;
        Types = types;
        Title = detail.Title;
        Summary = detail.Summary;
        Type = types.FirstOrDefault(t => t.Id == detail.Type.Id) ?? types[0];
        Sensitivity = Sensitivities.First(s => s.Value == detail.Sensitivity);
        Document = DossierDetailViewModel.Load(detail.ContentJson);
        foreach (var tag in detail.Tags)
        {
            Tags.Add(tag.Name);
        }

        ProfileImageId = detail.ProfileImageId;
        IsPinned = detail.IsPinned;
        IsArchived = detail.IsArchived;
        UpdatedAtUtc = detail.UpdatedAtUtc;
        EndLoading();
    }

    public IReadOnlyList<TypeChoice> Types { get; }

    public Guid? ProfileImageId { get; set; }

    public bool HasPortrait => Portrait is not null;

    partial void OnPortraitChanged(Bitmap? value) => OnPropertyChanged(nameof(HasPortrait));

    [RelayCommand]
    private Task OpenPortraitAsync() =>
        ProfileImageId is { } id && Attachments is { } attachments ? attachments.OpenMediaAsync(id) : Task.CompletedTask;

    protected override async Task<DateTime> SaveCoreAsync()
    {
        var saved = await _entities.UpdateAsync(Id, new EntityInput(
            Title, Summary, Type?.Id ?? Types[0].Id, Sensitivity?.Value ?? Domain.Common.Sensitivity.Internal,
            [.. Tags], ContentJson(), ContentText()));
        return saved.UpdatedAtUtc;
    }

    protected override string Fingerprint() =>
        string.Join('\u001f', BaseFingerprint(), Type?.Id.ToString() ?? string.Empty);

    partial void OnTypeChanged(TypeChoice? oldValue, TypeChoice? newValue)
    {
        if (newValue is null && oldValue is not null)
        {
            Type = oldValue;
            return;
        }

        MarkDirty();
    }
}
