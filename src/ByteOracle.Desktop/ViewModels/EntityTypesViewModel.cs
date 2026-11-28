using System.Collections.ObjectModel;
using Avalonia.Media;
using ByteOracle.Application.Records;
using ByteOracle.Application.Relationships;
using ByteOracle.Desktop.Localization;
using ByteOracle.Desktop.Services;
using ByteOracle.Desktop.ViewModels.Records;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ByteOracle.Desktop.ViewModels;

/// <summary>One type in the list on the left.</summary>
public sealed record TypeDefinitionRow(EntityTypeInfo Info)
{
    public string Label => RecordLabels.EntityType(Info.Key, Info.Label);

    public IBrush Brush => new SolidColorBrush(Avalonia.Media.Color.Parse(Info.Color));

    public string Icon => Info.Icon;

    public string Summary => Loc.Format("Types.Summary", Info.EntityCount, Info.Fields.Count);
}

/// <summary>A custom field being edited.</summary>
public sealed partial class CustomFieldRow(string? key, string label, FieldKind kind, bool multiple, IReadOnlyList<Choice<FieldKind>> kinds) : ObservableObject
{
    public string? Key { get; } = key;

    public IReadOnlyList<Choice<FieldKind>> Kinds { get; } = kinds;

    [ObservableProperty]
    private string _label = label;

    [ObservableProperty]
    private Choice<FieldKind>? _kind = kinds.FirstOrDefault(k => k.Value == kind) ?? kinds[0];

    [ObservableProperty]
    private bool _multiple = multiple;

    public CustomFieldInput ToInput() => new(Key, Label, Kind?.Value ?? FieldKind.Text, Multiple);

    partial void OnKindChanged(Choice<FieldKind>? oldValue, Choice<FieldKind>? newValue)
    {
        if (newValue is null && oldValue is not null)
        {
            Kind = oldValue; // ComboBox rebinding, not an edit
        }
    }
}

/// <summary>An icon offered for a type.</summary>
public sealed partial class IconChoice(string kind) : ObservableObject
{
    public string Kind { get; } = kind;

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>A color swatch offered for a type.</summary>
public sealed partial class ColorChoice(string hex) : ObservableObject
{
    public string Hex { get; } = hex;

    public IBrush Brush { get; } = new SolidColorBrush(Color.Parse(hex));

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>A tab of the Types &amp; fields page.</summary>
public sealed record TypesTab(bool Relationships, string Label);

/// <summary>"Types &amp; fields": create entity types and add custom fields to any type; relationship types on a second tab.</summary>
public sealed partial class EntityTypesViewModel : PageViewModel
{
    private static readonly string[] Icons =
    [
        "user", "users", "building-2", "network", "map-pin", "briefcase", "car", "truck", "ship", "plane", "smartphone", "laptop",
        "server", "landmark", "banknote", "wallet", "package", "gem", "flag", "anchor", "camera", "mail", "globe", "shield",
        "key-round", "fingerprint", "target", "crosshair", "radar", "skull", "swords", "pill",
    ];

    private static readonly string[] Palette =
    [
        "#3987E5", "#D95926", "#199E70", "#C98500", "#D55181", "#0CA30C",
        "#00B8D4", "#7A8CFF", "#B061D9", "#E5484D", "#8A9AAB", "#C2A878",
    ];

    private readonly IEntityService _entities;
    private readonly DialogService _dialogs;
    private readonly INotifier _notifier;

    [ObservableProperty]
    private TypeDefinitionRow? _selected;

    [ObservableProperty]
    private bool _isNew;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _color = Palette[6];

    [ObservableProperty]
    private string _icon = Icons[0];

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    private TypeDefinitionRow? _moveTarget;

    [ObservableProperty]
    private TypesTab? _tab;

    public EntityTypesViewModel(IEntityService entities, IRelationshipService relationships, DialogService dialogs, INotifier notifier)
    {
        Relationships = new RelationshipTypesViewModel(relationships, dialogs, notifier);
        Tabs = [new TypesTab(false, Loc.Get("Types.TabEntities")), new TypesTab(true, Loc.Get("Types.TabRelationships"))];
        _tab = Tabs[0];
        _entities = entities;
        _dialogs = dialogs;
        _notifier = notifier;
        IconChoices = [.. Icons.Select(i => new IconChoice(i))];
        ColorChoices = [.. Palette.Select(c => new ColorChoice(c))];
    }

    public ObservableCollection<TypeDefinitionRow> Types { get; } = [];

    public RelationshipTypesViewModel Relationships { get; }

    public IReadOnlyList<TypesTab> Tabs { get; }

    public bool ShowRelationships => Tab?.Relationships == true;

    public ObservableCollection<CustomFieldRow> Fields { get; } = [];

    public IReadOnlyList<IconChoice> IconChoices { get; }

    public IReadOnlyList<ColorChoice> ColorChoices { get; }

    public IReadOnlyList<Choice<FieldKind>> Kinds { get; } =
        [.. CustomField.Kinds.Select(k => new Choice<FieldKind>(k, Loc.Get($"FieldKind.{k}"), Brushes.Transparent))];

    /// <summary>Where the entities of a deleted type go.</summary>
    public IEnumerable<TypeDefinitionRow> MoveTargets => Types.Where(t => t != Selected);

    public bool HasEditor => Selected is not null || IsNew;

    public bool IsBuiltIn => !IsNew && Selected?.Info.IsBuiltIn == true;

    public bool CanRename => !IsBuiltIn;

    public bool CanDelete => !IsNew && Selected is { Info.IsBuiltIn: false };

    public bool NeedsMoveTarget => CanDelete && Selected!.Info.EntityCount > 0;

    public IBrush PreviewBrush => new SolidColorBrush(Avalonia.Media.Color.TryParse(Color, out var c) ? c : Colors.Gray);

    public string PreviewName => IsBuiltIn && Selected is { } s ? s.Label : (Name.Trim().Length > 0 ? Name.Trim() : Loc.Get("Types.NewName"));

    public string MoveHint => Selected is { } s ? Loc.Format("Types.MoveHint", s.Info.EntityCount) : string.Empty;

    public bool HasNoFields => Fields.Count == 0;

    public override async Task ActivateAsync()
    {
        await ReloadAsync(Selected?.Info.Id);
        await Relationships.ActivateAsync();
    }

    partial void OnTabChanged(TypesTab? oldValue, TypesTab? newValue)
    {
        if (newValue is null)
        {
            Tab = oldValue; // ListBox rebinding, not a choice
            return;
        }

        OnPropertyChanged(nameof(ShowRelationships));
    }

    partial void OnSelectedChanged(TypeDefinitionRow? value)
    {
        if (value is null)
        {
            RaiseEditor();
            return;
        }

        IsNew = false;
        Load(value.Info);
    }

    partial void OnNameChanged(string value) => OnPropertyChanged(nameof(PreviewName));

    partial void OnColorChanged(string value)
    {
        foreach (var choice in ColorChoices)
        {
            choice.IsSelected = string.Equals(choice.Hex, value, StringComparison.OrdinalIgnoreCase);
        }

        OnPropertyChanged(nameof(PreviewBrush));
    }

    partial void OnIconChanged(string value)
    {
        foreach (var choice in IconChoices)
        {
            choice.IsSelected = choice.Kind == value;
        }
    }

    [RelayCommand]
    private void New()
    {
        Selected = null;
        IsNew = true;
        Name = string.Empty;
        Icon = "package";
        Color = Palette[7];
        Fields.Clear();
        AddField();
        ErrorMessage = null;
        RaiseEditor();
    }

    [RelayCommand]
    private void PickIcon(IconChoice choice) => Icon = choice.Kind;

    [RelayCommand]
    private void PickColor(ColorChoice choice) => Color = choice.Hex;

    [RelayCommand]
    private void AddField()
    {
        Fields.Add(new CustomFieldRow(null, string.Empty, FieldKind.Text, false, Kinds));
        OnPropertyChanged(nameof(HasNoFields));
    }

    [RelayCommand]
    private void RemoveField(CustomFieldRow row)
    {
        Fields.Remove(row);
        OnPropertyChanged(nameof(HasNoFields));
    }

    [RelayCommand]
    private void MoveFieldUp(CustomFieldRow row)
    {
        var index = Fields.IndexOf(row);
        if (index > 0)
        {
            Fields.Move(index, index - 1);
        }
    }

    [RelayCommand]
    private void MoveFieldDown(CustomFieldRow row)
    {
        var index = Fields.IndexOf(row);
        if (index >= 0 && index < Fields.Count - 1)
        {
            Fields.Move(index, index + 1);
        }
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        // Rows left completely empty are ignored rather than rejected.
        var input = new EntityTypeInput(
            IsBuiltIn ? Selected!.Info.Label : Name,
            Icon,
            Color,
            [.. Fields.Where(f => f.Label.Trim().Length > 0 || f.Key is not null).Select(f => f.ToInput())]);
        try
        {
            var saved = IsNew ? await _entities.CreateTypeAsync(input) : await _entities.UpdateTypeAsync(Selected!.Info.Id, input);
            ErrorMessage = null;
            _notifier.Success(Loc.Get(IsNew ? "Types.Created" : "Types.Saved"), RecordLabels.EntityType(saved.Key, saved.Label));
            IsNew = false;
            await ReloadAsync(saved.Id);
        }
        catch (RecordValidationException ex)
        {
            ErrorMessage = ex.Message;
        }
    }

    [RelayCommand]
    private async Task DeleteAsync()
    {
        if (Selected is not { } row || !CanDelete)
        {
            return;
        }

        if (NeedsMoveTarget && MoveTarget is null)
        {
            ErrorMessage = Loc.Get("Types.ChooseMoveTarget");
            return;
        }

        var confirmed = await _dialogs.ConfirmAsync(
            Loc.Get("Types.DeleteTitle"),
            NeedsMoveTarget ? Loc.Format("Types.DeleteMoveMessage", row.Label, row.Info.EntityCount, MoveTarget!.Label) : Loc.Format("Types.DeleteMessage", row.Label),
            Loc.Get("Record.Delete"),
            isDanger: true);
        if (!confirmed)
        {
            return;
        }

        try
        {
            await _entities.DeleteTypeAsync(row.Info.Id, MoveTarget?.Info.Id);
            _notifier.Info(Loc.Get("Types.Deleted"), row.Label);
            await ReloadAsync(null);
        }
        catch (RecordValidationException ex)
        {
            ErrorMessage = ex.Message;
        }
    }

    private void Load(EntityTypeInfo info)
    {
        Name = info.Label;
        Icon = info.Icon;
        Color = info.Color;
        Fields.Clear();
        foreach (var field in info.Fields)
        {
            Fields.Add(new CustomFieldRow(field.Key, field.Label, field.Kind, field.Multiple, Kinds));
        }

        ErrorMessage = null;
        MoveTarget = null;
        RaiseEditor();
    }

    private async Task ReloadAsync(Guid? select)
    {
        var types = await _entities.ListTypesAsync();
        Types.Clear();
        foreach (var type in types)
        {
            Types.Add(new TypeDefinitionRow(type));
        }

        Selected = select is { } id ? Types.FirstOrDefault(t => t.Info.Id == id) : null;
        if (Selected is null && !IsNew)
        {
            Selected = Types.FirstOrDefault();
        }

        RaiseEditor();
    }

    private void RaiseEditor()
    {
        OnPropertyChanged(nameof(HasEditor));
        OnPropertyChanged(nameof(IsBuiltIn));
        OnPropertyChanged(nameof(CanRename));
        OnPropertyChanged(nameof(CanDelete));
        OnPropertyChanged(nameof(NeedsMoveTarget));
        OnPropertyChanged(nameof(MoveTargets));
        OnPropertyChanged(nameof(MoveHint));
        OnPropertyChanged(nameof(PreviewName));
        OnPropertyChanged(nameof(HasNoFields));
        OnColorChanged(Color);
        OnIconChanged(Icon);
    }
}
