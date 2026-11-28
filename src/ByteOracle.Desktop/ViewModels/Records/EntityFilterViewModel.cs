using System.Collections.ObjectModel;
using Avalonia.Media;
using ByteOracle.Application.Records;
using ByteOracle.Application.Settings;
using ByteOracle.Desktop.Localization;
using ByteOracle.Domain.Common;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ByteOracle.Desktop.ViewModels.Records;

/// <summary>A field that conditions can test, across all entity types.</summary>
public sealed record FieldOption(string Key, string Label, FieldKind Kind)
{
    public override string ToString() => Label;
}

/// <summary>One "field / comparison / value" row.</summary>
public sealed partial class ConditionRow : ObservableObject
{
    private readonly Action _changed;

    [ObservableProperty]
    private FieldOption? _field;

    [ObservableProperty]
    private Choice<FieldOperator>? _operator;

    [ObservableProperty]
    private string _value = string.Empty;

    public ConditionRow(IReadOnlyList<FieldOption> fields, IReadOnlyList<Choice<FieldOperator>> operators, Action changed, FieldCondition? condition = null)
    {
        Fields = fields;
        Operators = operators;
        _changed = changed;
        _field = condition is null ? null : fields.FirstOrDefault(f => f.Key == condition.FieldKey);
        _operator = operators.FirstOrDefault(o => o.Value == (condition?.Operator ?? FieldOperator.Contains));
        _value = condition?.Value ?? string.Empty;
    }

    public IReadOnlyList<FieldOption> Fields { get; }

    public IReadOnlyList<Choice<FieldOperator>> Operators { get; }

    public bool NeedsValue => Operator?.Value is not (FieldOperator.IsEmpty or FieldOperator.IsNotEmpty);

    public string ValuePlaceholder => Loc.Get(Field?.Kind switch
    {
        FieldKind.Date => "FieldHint.Date",
        FieldKind.Number => "FieldHint.Number",
        _ => "Filter.ValuePlaceholder",
    });

    /// <summary>The condition, or null while it is incomplete.</summary>
    public FieldCondition? ToCondition() =>
        Field is null || Operator is null || (NeedsValue && Value.Trim().Length == 0) ? null : new FieldCondition(Field.Key, Operator.Value, Value.Trim());

    partial void OnFieldChanged(FieldOption? oldValue, FieldOption? newValue)
    {
        if (newValue is null && oldValue is not null)
        {
            Field = oldValue; // ComboBox rebinding, not an edit
            return;
        }

        OnPropertyChanged(nameof(ValuePlaceholder));
        _changed();
    }

    partial void OnOperatorChanged(Choice<FieldOperator>? oldValue, Choice<FieldOperator>? newValue)
    {
        if (newValue is null && oldValue is not null)
        {
            Operator = oldValue;
            return;
        }

        OnPropertyChanged(nameof(NeedsValue));
        _changed();
    }

    partial void OnValueChanged(string value) => _changed();
}

/// <summary>A sensitivity level that can be switched on as a filter.</summary>
public sealed partial class SensitivityToggle(Choice<Sensitivity> choice, Action changed) : ObservableObject
{
    public Choice<Sensitivity> Choice { get; } = choice;

    public string Label => Choice.Label;

    public IBrush Brush => Choice.Brush;

    [ObservableProperty]
    private bool _isOn;

    partial void OnIsOnChanged(bool value) => changed();
}

/// <summary>
/// Advanced filters for the entity list (sensitivity, tags, photo, field conditions) and named views saved in the vault.
/// Raises <see cref="Changed"/> whenever the effective filter changes.
/// </summary>
public sealed partial class EntityFilterViewModel : ObservableObject
{
    private readonly IVaultSettings _settings;
    private bool _quiet;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string? _tagToAdd;

    [ObservableProperty]
    private Choice<bool?>? _photo;

    [ObservableProperty]
    private string _viewName = string.Empty;

    public EntityFilterViewModel(IVaultSettings settings)
    {
        _settings = settings;
        Sensitivities = [.. RecordLabels.Sensitivities().Select(s => new SensitivityToggle(s, RaiseChanged))];
        PhotoChoices =
        [
            new(null, Loc.Get("Filter.PhotoAny"), Brushes.Transparent),
            new(true, Loc.Get("Filter.PhotoWith"), Brushes.Transparent),
            new(false, Loc.Get("Filter.PhotoWithout"), Brushes.Transparent),
        ];
        _photo = PhotoChoices[0];
        Operators = [.. Enum.GetValues<FieldOperator>().Select(o => new Choice<FieldOperator>(o, Loc.Get($"Filter.Op.{o}"), Brushes.Transparent))];
        Tags.CollectionChanged += (_, _) => RaiseChanged();
        Conditions.CollectionChanged += (_, _) => RaiseChanged();
    }

    public event EventHandler? Changed;

    public IReadOnlyList<SensitivityToggle> Sensitivities { get; }

    public IReadOnlyList<Choice<bool?>> PhotoChoices { get; }

    public IReadOnlyList<Choice<FieldOperator>> Operators { get; }

    public ObservableCollection<string> Tags { get; } = [];

    public ObservableCollection<string> TagChoices { get; } = [];

    public ObservableCollection<ConditionRow> Conditions { get; } = [];

    public ObservableCollection<SavedEntityView> Views { get; } = [];

    public IReadOnlyList<FieldOption> FieldOptions { get; private set; } = [];

    public int ActiveCount => Current(null, null, false).Count;

    public bool HasActive => ActiveCount > 0;

    public bool HasViews => Views.Count > 0;

    public string ToggleLabel => HasActive ? Loc.Format("Filter.ButtonCount", ActiveCount) : Loc.Get("Filter.Button");

    /// <summary>Loads tags, fields of all types and saved views.</summary>
    public async Task LoadAsync(IReadOnlyList<EntityTypeInfo> types, IEnumerable<string> tags)
    {
        TagChoices.Clear();
        foreach (var tag in tags.Order(StringComparer.CurrentCultureIgnoreCase))
        {
            TagChoices.Add(tag);
        }

        var options = new List<FieldOption>();
        foreach (var type in types)
        {
            foreach (var field in type.Sections.SelectMany(s => s.Fields))
            {
                if (options.All(o => o.Key != field.Key))
                {
                    var label = field.Label is { } custom ? $"{custom} ({RecordLabels.EntityType(type.Key, type.Label)})" : Loc.Get($"Field.{field.Key}");
                    options.Add(new FieldOption(field.Key, label, field.Kind));
                }
            }
        }

        FieldOptions = options;
        OnPropertyChanged(nameof(FieldOptions));

        Views.Clear();
        foreach (var view in await _settings.GetAsync(VaultSettingKeys.SavedEntityViews))
        {
            Views.Add(view);
        }

        OnPropertyChanged(nameof(HasViews));
    }

    /// <summary>The filter as it stands, combined with the page's type chip, search text and archive switch.</summary>
    public EntityFilter Current(Guid? typeId, string? text, bool includeArchived) => new(
        typeId,
        string.IsNullOrWhiteSpace(text) ? null : text,
        Tags.Count > 0 ? [.. Tags] : null,
        Sensitivities.Where(s => s.IsOn).Select(s => s.Choice.Value).ToList() is { Count: > 0 } on ? on : null,
        Photo?.Value,
        Conditions.Select(c => c.ToCondition()).OfType<FieldCondition>().ToList() is { Count: > 0 } conditions ? conditions : null,
        includeArchived);

    /// <summary>Sets every control from a saved filter (the page applies type, text and archive itself).</summary>
    public void Apply(EntityFilter filter)
    {
        _quiet = true;
        try
        {
            foreach (var toggle in Sensitivities)
            {
                toggle.IsOn = filter.Sensitivities?.Contains(toggle.Choice.Value) == true;
            }

            Tags.Clear();
            foreach (var tag in filter.Tags ?? [])
            {
                Tags.Add(tag);
            }

            Photo = PhotoChoices.First(p => p.Value == filter.HasPhoto);
            Conditions.Clear();
            foreach (var condition in filter.Conditions ?? [])
            {
                Conditions.Add(new ConditionRow(FieldOptions, Operators, RaiseChanged, condition));
            }

            IsOpen = filter.Count > 0 || IsOpen;
        }
        finally
        {
            _quiet = false;
        }

        RaiseChanged();
    }

    public async Task SaveViewAsync(EntityFilter filter)
    {
        var name = ViewName.Trim();
        if (name.Length == 0)
        {
            return;
        }

        var existing = Views.FirstOrDefault(v => string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase));
        var view = new SavedEntityView(existing?.Id ?? Guid.NewGuid(), name, filter);
        if (existing is not null)
        {
            Views[Views.IndexOf(existing)] = view;
        }
        else
        {
            Views.Add(view);
        }

        await _settings.SetAsync(VaultSettingKeys.SavedEntityViews, [.. Views]);
        ViewName = string.Empty;
        OnPropertyChanged(nameof(HasViews));
    }

    [RelayCommand]
    private void Toggle() => IsOpen = !IsOpen;

    [RelayCommand]
    private void AddCondition() => Conditions.Add(new ConditionRow(FieldOptions, Operators, RaiseChanged));

    [RelayCommand]
    private void RemoveCondition(ConditionRow row) => Conditions.Remove(row);

    [RelayCommand]
    private void RemoveTag(string tag) => Tags.Remove(tag);

    [RelayCommand]
    private void Clear() => Apply(new EntityFilter());

    [RelayCommand]
    private async Task DeleteViewAsync(SavedEntityView view)
    {
        Views.Remove(view);
        await _settings.SetAsync(VaultSettingKeys.SavedEntityViews, [.. Views]);
        OnPropertyChanged(nameof(HasViews));
    }

    partial void OnTagToAddChanged(string? value)
    {
        if (!string.IsNullOrWhiteSpace(value) && !Tags.Contains(value, StringComparer.CurrentCultureIgnoreCase))
        {
            Tags.Add(value);
        }

        if (value is not null)
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(() => TagToAdd = null);
        }
    }

    partial void OnPhotoChanged(Choice<bool?>? oldValue, Choice<bool?>? newValue)
    {
        if (newValue is null && oldValue is not null)
        {
            Photo = oldValue;
            return;
        }

        RaiseChanged();
    }

    private void RaiseChanged()
    {
        if (_quiet)
        {
            return;
        }

        OnPropertyChanged(nameof(ActiveCount));
        OnPropertyChanged(nameof(HasActive));
        OnPropertyChanged(nameof(ToggleLabel));
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
