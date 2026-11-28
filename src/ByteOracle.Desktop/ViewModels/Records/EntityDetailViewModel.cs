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
    private string _savedLinks = string.Empty;

    [ObservableProperty]
    private TypeChoice? _type;

    /// <summary>Decoded profile photo (owned by the media cache), or null.</summary>
    [ObservableProperty]
    private Bitmap? _portrait;

    public EntityDetailViewModel(EntityDetail detail, IEntityService entities, IReadOnlyList<TypeChoice> types, IReadOnlyList<string> allTags, ProfileFieldServices fieldServices)
        : base(detail.Id, detail.RefCode, detail.CreatedAtUtc, allTags)
    {
        _entities = entities;
        Types = types;
        Title = detail.Title;
        Summary = detail.Summary;
        Type = types.FirstOrDefault(t => t.Id == detail.Type.Id) ?? types[0];
        Fields = new ProfileFieldsViewModel(detail.Id, Type.Info.Key, detail.FieldValues, fieldServices);
        Fields.Changed += (_, _) =>
        {
            RaiseProfile();
            MarkDirty();
        };
        Localization.Loc.Instance.CultureChanged += OnCultureChanged;
        _savedLinks = string.Join(',', detail.FieldValues.Values.SelectMany(v => v).Select(v => v.LinkedId).OfType<Guid>().Order());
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

    /// <summary>Typed profile fields (fact sheet) for the current type.</summary>
    public ProfileFieldsViewModel Fields { get; }

    public bool IsPerson => Type?.Info.Key == "person";

    public string? AliasesLine => IsPerson ? ProfileSummary.Aliases(Fields) : null;

    public string? LifeLine => IsPerson ? ProfileSummary.Life(Fields, DateOnly.FromDateTime(DateTime.Today)) : null;

    public string? WorkPrefix => IsPerson ? ProfileSummary.WorkPrefix(Fields) : null;

    /// <summary>The employer value, shown after <see cref="WorkPrefix"/> (as a link when it points to a record).</summary>
    public FieldValueViewModel? Employer => IsPerson ? Fields.First(Application.Records.FieldCatalog.Employer) : null;

    public bool HasWork => WorkPrefix is not null;

    public string? MrzLine1 => Strip?.Line1;

    public string? MrzLine2 => Strip?.Line2;

    public bool HasMrz => Strip is not null;

    private (string Line1, string Line2)? Strip => IsPerson ? ProfileSummary.IdentityStrip(Fields, Title, RefCode) : null;

    /// <summary>Re-evaluates the header lines (after field, title, type or language changes).</summary>
    public void RaiseProfile()
    {
        OnPropertyChanged(nameof(IsPerson));
        OnPropertyChanged(nameof(AliasesLine));
        OnPropertyChanged(nameof(LifeLine));
        OnPropertyChanged(nameof(WorkPrefix));
        OnPropertyChanged(nameof(Employer));
        OnPropertyChanged(nameof(HasWork));
        OnPropertyChanged(nameof(MrzLine1));
        OnPropertyChanged(nameof(MrzLine2));
        OnPropertyChanged(nameof(HasMrz));
    }

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName == nameof(Title) && Fields is not null)
        {
            OnPropertyChanged(nameof(MrzLine1));
            OnPropertyChanged(nameof(MrzLine2));
            OnPropertyChanged(nameof(HasMrz));
        }
    }

    protected override void OnDisposing() => Localization.Loc.Instance.CultureChanged -= OnCultureChanged;

    /// <summary>Field labels, hints and the summary sentence follow the UI language.</summary>
    private void OnCultureChanged(object? sender, EventArgs e)
    {
        Fields.Rebuild(Fields.TypeKey);
        RaiseProfile();
    }

    [RelayCommand]
    private Task AddPhotoAsync() => Attachments?.AddCommand.ExecuteAsync(null) ?? Task.CompletedTask;

    [RelayCommand]
    private Task OpenEmployerAsync() => Employer?.OpenLinkedCommand.ExecuteAsync(null) ?? Task.CompletedTask;

    public bool HasPortrait => Portrait is not null;

    partial void OnPortraitChanged(Bitmap? value) => OnPropertyChanged(nameof(HasPortrait));

    [RelayCommand]
    private Task OpenPortraitAsync() =>
        ProfileImageId is { } id && Attachments is { } attachments ? attachments.OpenMediaAsync(id) : Task.CompletedTask;

    protected override async Task<DateTime> SaveCoreAsync()
    {
        var fields = Fields.ToInput();
        var links = string.Join(',', fields.Values.SelectMany(v => v).Select(v => v.LinkedId).OfType<Guid>().Order());
        var saved = await _entities.UpdateAsync(Id, new EntityInput(
            Title, Summary, Type?.Id ?? Types[0].Id, Sensitivity?.Value ?? Domain.Common.Sensitivity.Internal,
            [.. Tags], ContentJson(), ContentText(), fields));
        if (links != _savedLinks)
        {
            // Linked fields create or remove connections; show them right away.
            _savedLinks = links;
            if (Connections is { } connections)
            {
                await connections.ReloadAsync();
            }
        }

        return saved.UpdatedAtUtc;
    }

    protected override string Fingerprint() =>
        string.Join('\u001f', BaseFingerprint(), Type?.Id.ToString() ?? string.Empty, Fields?.Fingerprint() ?? string.Empty);

    partial void OnTypeChanged(TypeChoice? oldValue, TypeChoice? newValue)
    {
        if (newValue is null && oldValue is not null)
        {
            Type = oldValue;
            return;
        }

        if (newValue is not null && Fields is not null && Fields.TypeKey != newValue.Info.Key)
        {
            Fields.Rebuild(newValue.Info.Key);
            OnPropertyChanged(nameof(Fields));
            RaiseProfile();
        }

        MarkDirty();
    }
}
