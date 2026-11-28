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

/// <summary>One relationship type in the list on the left.</summary>
public sealed record RelationshipTypeRow(RelationshipTypeInfo Info)
{
    public string Label => RecordLabels.Relationship(Info);

    /// <summary>"child of ⇄ parent of" for one-way types, the label alone for mutual ones.</summary>
    public string Reading => Info.IsDirected ? $"{Label} ⇄ {RecordLabels.Relationship(Info, inverse: true)}" : Label;

    public IBrush Brush => new SolidColorBrush(Color.Parse(Info.Color));

    public string Icon => Info.IsDirected ? "arrow-right" : "link";

    public string Summary => Loc.Format("RelTypes.Summary", Info.LinkCount);
}

/// <summary>
/// The "Relationship types" tab of Types &amp; fields: user-defined link types next to the built-in ones.
/// Built-in types only change color; custom ones can be renamed, turned around and deleted.
/// </summary>
public sealed partial class RelationshipTypesViewModel : ViewModelBase
{
    private static readonly string[] Palette =
    [
        "#3987E5", "#D95926", "#199E70", "#C98500", "#D55181", "#0CA30C",
        "#00B8D4", "#7A8CFF", "#B061D9", "#E5484D", "#8A9AAB", "#C2A878",
    ];

    private readonly IRelationshipService _relationships;
    private readonly DialogService _dialogs;
    private readonly INotifier _notifier;

    [ObservableProperty]
    private RelationshipTypeRow? _selected;

    [ObservableProperty]
    private bool _isNew;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _inverseName = string.Empty;

    [ObservableProperty]
    private bool _isDirected;

    [ObservableProperty]
    private string _color = Palette[7];

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    private RelationshipTypeRow? _moveTarget;

    public RelationshipTypesViewModel(IRelationshipService relationships, DialogService dialogs, INotifier notifier)
    {
        _relationships = relationships;
        _dialogs = dialogs;
        _notifier = notifier;
        ColorChoices = [.. Palette.Select(c => new ColorChoice(c))];
    }

    public ObservableCollection<RelationshipTypeRow> Types { get; } = [];

    public IReadOnlyList<ColorChoice> ColorChoices { get; }

    /// <summary>Types the links of a deleted type can move to (not itself, not mentions or attachments).</summary>
    public IEnumerable<RelationshipTypeRow> MoveTargets => Types.Where(t => t != Selected && !t.Info.IsManaged);

    public bool HasEditor => Selected is not null || IsNew;

    public bool IsBuiltIn => !IsNew && Selected?.Info.IsBuiltIn == true;

    public bool CanRename => !IsBuiltIn;

    public bool CanDelete => !IsNew && Selected is { Info.IsBuiltIn: false };

    public bool NeedsMoveTarget => CanDelete && Selected!.Info.LinkCount > 0;

    public IBrush PreviewBrush => new SolidColorBrush(Avalonia.Media.Color.TryParse(Color, out var c) ? c : Colors.Gray);

    public string PreviewName => IsBuiltIn && Selected is { } s ? s.Label : (Name.Trim().Length > 0 ? Name.Trim() : Loc.Get("RelTypes.NewName"));

    /// <summary>"A godparent of B · B godchild of A", or the mutual hint.</summary>
    public string Example
    {
        get
        {
            if (IsBuiltIn && Selected is { } s)
            {
                return s.Info.IsDirected ? Loc.Format("RelTypes.Example", s.Label, RecordLabels.Relationship(s.Info, inverse: true)) : Loc.Get("RelTypes.Mutual");
            }

            if (!IsDirected)
            {
                return Loc.Get("RelTypes.Mutual");
            }

            var forward = Name.Trim().Length > 0 ? Name.Trim() : "…";
            var back = InverseName.Trim().Length > 0 ? InverseName.Trim() : "…";
            return Loc.Format("RelTypes.Example", forward, back);
        }
    }

    public string MoveHint => Selected is { } s ? Loc.Format("RelTypes.MoveHint", s.Info.LinkCount) : string.Empty;

    public Task ActivateAsync() => ReloadAsync(Selected?.Info.Id);

    partial void OnSelectedChanged(RelationshipTypeRow? value)
    {
        if (value is null)
        {
            RaiseEditor();
            return;
        }

        IsNew = false;
        Name = value.Info.Label;
        InverseName = value.Info.IsDirected ? value.Info.InverseLabel : string.Empty;
        IsDirected = value.Info.IsDirected;
        Color = value.Info.Color;
        ErrorMessage = null;
        MoveTarget = null;
        RaiseEditor();
    }

    partial void OnNameChanged(string value)
    {
        OnPropertyChanged(nameof(PreviewName));
        OnPropertyChanged(nameof(Example));
    }

    partial void OnInverseNameChanged(string value) => OnPropertyChanged(nameof(Example));

    partial void OnIsDirectedChanged(bool value) => OnPropertyChanged(nameof(Example));

    partial void OnColorChanged(string value)
    {
        foreach (var choice in ColorChoices)
        {
            choice.IsSelected = string.Equals(choice.Hex, value, StringComparison.OrdinalIgnoreCase);
        }

        OnPropertyChanged(nameof(PreviewBrush));
    }

    [RelayCommand]
    private void New()
    {
        Selected = null;
        IsNew = true;
        Name = string.Empty;
        InverseName = string.Empty;
        IsDirected = false;
        Color = Palette[7];
        ErrorMessage = null;
        RaiseEditor();
    }

    [RelayCommand]
    private void PickColor(ColorChoice choice) => Color = choice.Hex;

    [RelayCommand]
    private async Task SaveAsync()
    {
        var input = new RelationshipTypeInput(Name, InverseName, IsDirected, Color);
        try
        {
            var saved = IsNew ? await _relationships.CreateTypeAsync(input) : await _relationships.UpdateTypeAsync(Selected!.Info.Id, input);
            ErrorMessage = null;
            _notifier.Success(Loc.Get(IsNew ? "RelTypes.Created" : "RelTypes.Saved"), RecordLabels.Relationship(saved));
            IsNew = false;
            await ReloadAsync(saved.Id);
        }
        catch (RecordValidationException ex)
        {
            ErrorMessage = Message(ex);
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
            ErrorMessage = Loc.Get("RelTypes.ChooseMoveTarget");
            return;
        }

        var confirmed = await _dialogs.ConfirmAsync(
            Loc.Get("RelTypes.DeleteTitle"),
            NeedsMoveTarget ? Loc.Format("RelTypes.DeleteMoveMessage", row.Label, row.Info.LinkCount, MoveTarget!.Label) : Loc.Format("RelTypes.DeleteMessage", row.Label),
            Loc.Get("Record.Delete"),
            isDanger: true);
        if (!confirmed)
        {
            return;
        }

        try
        {
            await _relationships.DeleteTypeAsync(row.Info.Id, NeedsMoveTarget ? MoveTarget!.Info.Id : null);
            _notifier.Info(Loc.Get("RelTypes.Deleted"), row.Label);
            await ReloadAsync(null);
        }
        catch (RecordValidationException ex)
        {
            ErrorMessage = Message(ex);
        }
    }

    private static string Message(RecordValidationException ex)
    {
        var text = Loc.Instance[$"RelTypes.Error.{ex.Field}"];
        return text.StartsWith('[') ? ex.Message : text;
    }

    private async Task ReloadAsync(Guid? select)
    {
        // Managed types (mentions, attachments) are not edited here.
        var types = (await _relationships.ListTypesAsync())
            .Where(t => !t.IsManaged)
            .Select(t => new RelationshipTypeRow(t))
            .OrderBy(r => r.Info.IsBuiltIn)
            .ThenBy(r => r.Label, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        Types.Clear();
        foreach (var row in types)
        {
            Types.Add(row);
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
        OnPropertyChanged(nameof(Example));
        OnColorChanged(Color);
    }
}
