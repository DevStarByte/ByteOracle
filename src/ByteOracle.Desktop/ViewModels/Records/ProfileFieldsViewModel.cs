using System.Collections.ObjectModel;
using Avalonia.Threading;
using ByteOracle.Application.Records;
using ByteOracle.Application.Search;
using ByteOracle.Desktop.Localization;
using ByteOracle.Desktop.Services;
using ByteOracle.Domain.Objects;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ByteOracle.Desktop.ViewModels.Records;

/// <summary>Services the profile fields need (search for links, opening records, copying values).</summary>
public sealed record ProfileFieldServices(ISearchService Search, RecordNavigator Navigator, IPlatformServices Platform);

/// <summary>
/// The fact sheet of an entity: typed fields grouped in sections, laid out in two columns.
/// Values of fields the current type does not have are kept, so switching type and back loses nothing.
/// </summary>
public sealed class ProfileFieldsViewModel
{
    private readonly Dictionary<string, List<FieldValue>> _all;
    private readonly ProfileFieldServices _services;
    private readonly Guid _ownerId;

    public ProfileFieldsViewModel(Guid ownerId, EntityTypeInfo type, IReadOnlyDictionary<string, IReadOnlyList<FieldValue>> values, ProfileFieldServices services)
    {
        _ownerId = ownerId;
        _services = services;
        _all = values.ToDictionary(v => v.Key, v => v.Value.ToList());
        Type = type;
        Build(type);
    }

    /// <summary>Raised on every edit (text, label, approximate flag, link, added or removed value).</summary>
    public event EventHandler? Changed;

    public EntityTypeInfo Type { get; private set; }

    public string TypeKey => Type.Key;

    public ObservableCollection<FieldSectionViewModel> LeftSections { get; } = [];

    public ObservableCollection<FieldSectionViewModel> RightSections { get; } = [];

    public bool HasFields => LeftSections.Count + RightSections.Count > 0;

    public IEnumerable<FieldViewModel> Fields => LeftSections.Concat(RightSections).SelectMany(s => s.Fields);

    /// <summary>Switches to another type's fields (or the same type after a language or schema change), keeping values.</summary>
    public void Rebuild(EntityTypeInfo type)
    {
        Capture();
        Type = type;
        Build(type);
    }

    /// <summary>Non-empty values of one field of the current type.</summary>
    public IReadOnlyList<FieldValueViewModel> Values(string key) =>
        Fields.FirstOrDefault(f => f.Definition.Key == key)?.Values.Where(v => !v.IsEmpty).ToList() ?? [];

    public FieldValueViewModel? First(string key) => Values(key) is { Count: > 0 } values ? values[0] : null;

    /// <summary>Values to save for the current type. Dates that cannot be read are left out (the field shows why).</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<FieldValue>> ToInput() =>
        Fields.ToDictionary(
            f => f.Definition.Key,
            f => (IReadOnlyList<FieldValue>)f.Values.Where(v => !v.IsEmpty && !v.IsInvalid).Select(v => v.ToModel()).ToList());

    public string Fingerprint() => string.Join('\u001d', Fields.Select(f => f.Definition.Key + "=" + string.Join('\u001c', f.Values.Where(v => !v.IsEmpty).Select(v => v.Fingerprint()))));

    internal void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    private void Capture()
    {
        foreach (var field in Fields)
        {
            _all[field.Definition.Key] = field.Values.Where(v => !v.IsEmpty).Select(v => v.ToModel()).ToList();
        }
    }

    private void Build(EntityTypeInfo type)
    {
        foreach (var field in Fields)
        {
            field.Dispose();
        }

        LeftSections.Clear();
        RightSections.Clear();
        foreach (var section in type.Sections)
        {
            var vm = new FieldSectionViewModel(section.Key,
                [.. section.Fields.Select(f => new FieldViewModel(f, _all.GetValueOrDefault(f.Key) ?? [], this, _services, _ownerId))]);
            (section.Column == 0 ? LeftSections : RightSections).Add(vm);
        }
    }
}

public sealed class FieldSectionViewModel(string key, IReadOnlyList<FieldViewModel> fields)
{
    public string Key { get; } = key;

    public string Title => Loc.Get($"FieldSection.{Key}");

    public IReadOnlyList<FieldViewModel> Fields { get; } = fields;
}

/// <summary>One field; always shows at least one (possibly empty) value row to type into.</summary>
public sealed partial class FieldViewModel : ObservableObject, IDisposable
{
    private readonly ProfileFieldsViewModel _owner;
    private readonly ProfileFieldServices _services;
    private readonly Guid _recordId;

    public FieldViewModel(FieldDefinition definition, IReadOnlyList<FieldValue> values, ProfileFieldsViewModel owner, ProfileFieldServices services, Guid recordId)
    {
        Definition = definition;
        _owner = owner;
        _services = services;
        _recordId = recordId;
        foreach (var value in values.Take(definition.Multiple ? int.MaxValue : 1))
        {
            Values.Add(new FieldValueViewModel(this, value, services, recordId));
        }

        if (Values.Count == 0)
        {
            Values.Add(new FieldValueViewModel(this, new FieldValue(string.Empty), services, recordId));
        }
    }

    public FieldDefinition Definition { get; }

    public ObservableCollection<FieldValueViewModel> Values { get; } = [];

    public string Label => Definition.Label ?? Loc.Get($"Field.{Definition.Key}");

    public string Placeholder => Loc.Get(Definition.Kind switch
    {
        FieldKind.Date => "FieldHint.Date",
        FieldKind.Phone => "FieldHint.Phone",
        FieldKind.Email => "FieldHint.Email",
        FieldKind.Handle => "FieldHint.Handle",
        FieldKind.Url => "FieldHint.Url",
        FieldKind.Number => "FieldHint.Number",
        _ when Definition.CanLink => "FieldHint.Link",
        _ => "FieldHint.Text",
    });

    /// <summary>"Add another" is offered for multi-value fields once the last row has content.</summary>
    public bool CanAddMore => Definition.Multiple && Values.All(v => !v.IsEmpty);

    public bool IsMultiline => Definition.Kind == FieldKind.MultilineText;

    public void Dispose()
    {
        foreach (var value in Values)
        {
            value.Dispose();
        }
    }

    internal void OnValueChanged()
    {
        OnPropertyChanged(nameof(CanAddMore));
        _owner.RaiseChanged();
    }

    [RelayCommand]
    private void AddValue()
    {
        Values.Add(new FieldValueViewModel(this, new FieldValue(string.Empty), _services, _recordId) { FocusRequested = true });
        OnPropertyChanged(nameof(CanAddMore));
    }

    internal void Remove(FieldValueViewModel value)
    {
        value.Dispose();
        if (Values.Count > 1)
        {
            Values.Remove(value);
        }
        else
        {
            value.Clear();
        }

        OnValueChanged();
    }
}

/// <summary>One value row: text, optional label, approximate flag for dates, optional link to a record.</summary>
public sealed partial class FieldValueViewModel : ObservableObject, IDisposable
{
    private readonly FieldViewModel _field;
    private readonly ProfileFieldServices _services;
    private readonly Guid _recordId;
    private readonly DispatcherTimer _suggest;
    private bool _picking;

    [ObservableProperty]
    private string _text;

    [ObservableProperty]
    private string _label;

    [ObservableProperty]
    private bool _approximate;

    [ObservableProperty]
    private Guid? _linkedId;

    [ObservableProperty]
    private bool _isEditing;

    public FieldValueViewModel(FieldViewModel field, FieldValue value, ProfileFieldServices services, Guid recordId)
    {
        _field = field;
        _services = services;
        _recordId = recordId;
        _text = value.Text;
        _label = value.Label ?? string.Empty;
        _approximate = value.Approximate;
        _linkedId = value.LinkedId;
        _suggest = Debounce.Create(170, () => SuggestAsync());
    }

    public FieldDefinition Definition => _field.Definition;

    public ObservableCollection<FieldSuggestion> Suggestions { get; } = [];

    public bool HasSuggestions => Suggestions.Count > 0;

    /// <summary>Set for a freshly added row so the view focuses it.</summary>
    public bool FocusRequested { get; set; }

    public bool IsEmpty => string.IsNullOrWhiteSpace(Text);

    public bool IsLinked => LinkedId is not null;

    public bool IsDate => Definition.Kind == FieldKind.Date;

    public bool HasLabel => Definition.HasLabel;

    public bool CanLink => Definition.CanLink;

    public bool IsMultiline => Definition.Kind == FieldKind.MultilineText;

    public bool IsSingleLine => !IsMultiline;

    public bool CanCopy => !IsEmpty && Definition.Kind is FieldKind.Phone or FieldKind.Email or FieldKind.Handle or FieldKind.Url
                           || (!IsEmpty && Definition.Key == FieldCatalog.IdDocument);

    public bool CanRemove => !IsEmpty || _field.Values.Count > 1;

    public string Placeholder => _field.Placeholder;

    public string LabelPlaceholder => Loc.Get(Definition.Kind switch
    {
        FieldKind.Phone => "FieldLabel.Phone",
        FieldKind.Email => "FieldLabel.Email",
        FieldKind.Handle => "FieldLabel.Handle",
        _ when Definition.Key == FieldCatalog.IdDocument => "FieldLabel.Document",
        _ => "FieldLabel.Generic",
    });

    /// <summary>The date could not be read; it is not saved until corrected.</summary>
    public bool IsInvalid => !IsEmpty && ((IsDate && !PartialDate.TryParse(Text, out _)) || (IsNumber && !IsReadableNumber(Text)));

    public bool IsNumber => Definition.Kind == FieldKind.Number;

    /// <summary>Line under a date: readable form and age, or how to fix it.</summary>
    public string? Hint
    {
        get
        {
            if (IsNumber && IsInvalid)
            {
                return Loc.Get("FieldHint.InvalidNumber");
            }

            if (!IsDate || IsEmpty)
            {
                return null;
            }

            if (!PartialDate.TryParse(Text, out var date))
            {
                return Loc.Get("FieldHint.InvalidDate");
            }

            var readable = date.Format(Loc.Instance.Culture);
            if (Approximate)
            {
                readable = Loc.Format("Profile.Around", readable);
            }

            var showAge = Definition.Key is FieldCatalog.BirthDate or FieldCatalog.Founded;
            if (!showAge)
            {
                return readable;
            }

            var age = date.AgeOn(DateOnly.FromDateTime(DateTime.Today));
            return Loc.Format(date.Day is null || Approximate ? "FieldHint.AgeAbout" : "FieldHint.Age", readable, age);
        }
    }

    public bool HasHint => Hint is not null;

    private static bool IsReadableNumber(string text) =>
        decimal.TryParse(text.Trim().Replace(',', '.'), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out _);

    public FieldValue ToModel() => new(Text.Trim(), HasLabel && Label.Trim().Length > 0 ? Label.Trim() : null, IsDate && Approximate, LinkedId);

    public string Fingerprint() => string.Join('\u001b', Text.Trim(), Label.Trim(), Approximate, LinkedId);

    public void Clear()
    {
        Text = string.Empty;
        Label = string.Empty;
        Approximate = false;
        LinkedId = null;
    }

    public void Dispose()
    {
        _suggest.Stop();
        Suggestions.Clear();
    }

    partial void OnTextChanged(string value)
    {
        if (!_picking && LinkedId is not null)
        {
            LinkedId = null; // typing over a linked value turns it back into plain text
        }

        if (CanLink && IsEditing && !_picking)
        {
            _suggest.Stop();
            _suggest.Start();
        }

        Notify();
    }

    partial void OnLabelChanged(string value) => _field.OnValueChanged();

    partial void OnApproximateChanged(bool value) => Notify();

    partial void OnLinkedIdChanged(Guid? value)
    {
        OnPropertyChanged(nameof(IsLinked));
        _field.OnValueChanged();
    }

    partial void OnIsEditingChanged(bool value)
    {
        if (!value)
        {
            // Leave time for a click on a suggestion to land before the list closes.
            DispatcherTimer.RunOnce(ClearSuggestions, TimeSpan.FromMilliseconds(200));
        }
    }

    [RelayCommand]
    private void Remove() => _field.Remove(this);

    [RelayCommand]
    private void ToggleApproximate() => Approximate = !Approximate;

    [RelayCommand]
    private Task CopyAsync() => _services.Platform.CopySensitiveAsync(Text.Trim(), TimeSpan.FromSeconds(60));

    [RelayCommand]
    private Task OpenLinkedAsync() => LinkedId is { } id ? _services.Navigator.OpenAsync(ObjectKind.Entity, id) : Task.CompletedTask;

    [RelayCommand]
    private void Pick(LinkCandidate candidate)
    {
        _picking = true;
        Text = candidate.Hit.Title;
        LinkedId = candidate.Hit.Id;
        _picking = false;
        ClearSuggestions();
    }

    private void Notify()
    {
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(IsInvalid));
        OnPropertyChanged(nameof(Hint));
        OnPropertyChanged(nameof(HasHint));
        OnPropertyChanged(nameof(CanCopy));
        OnPropertyChanged(nameof(CanRemove));
        _field.OnValueChanged();
    }

    private void ClearSuggestions()
    {
        Suggestions.Clear();
        OnPropertyChanged(nameof(HasSuggestions));
    }

    private async Task SuggestAsync()
    {
        var query = Text.Trim();
        if (query.Length < 1 || LinkedId is not null)
        {
            ClearSuggestions();
            return;
        }

        var hits = await _services.Search.SearchAsync(query, SearchScope.Entities, 12);
        Suggestions.Clear();
        foreach (var hit in hits.Where(h => h.Id != _recordId && h.TypeKey is { } t && Definition.AcceptsLinkTo(t)).Take(6))
        {
            Suggestions.Add(new FieldSuggestion(new LinkCandidate(hit), this));
        }

        OnPropertyChanged(nameof(HasSuggestions));
    }
}

/// <summary>A record offered while typing into a linkable field.</summary>
public sealed record FieldSuggestion(LinkCandidate Candidate, FieldValueViewModel Owner);
