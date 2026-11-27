using System.Collections.ObjectModel;
using ByteOracle.Desktop.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ByteOracle.Desktop.ViewModels;

public sealed record PaletteCommand(string Title, string Icon, string Hint, Action Execute);

/// <summary>
/// Ctrl+K overlay. Phase 0 offers navigation and vault commands; record search is added in Phase 1.
/// </summary>
public sealed partial class CommandPaletteViewModel : ViewModelBase
{
    private readonly ShellViewModel _shell;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _query = string.Empty;

    [ObservableProperty]
    private PaletteCommand? _selected;

    public CommandPaletteViewModel(ShellViewModel shell)
    {
        _shell = shell;
    }

    public ObservableCollection<PaletteCommand> Results { get; } = [];

    public bool HasNoResults => Results.Count == 0;

    public void Open()
    {
        Query = string.Empty;
        Refresh();
        IsOpen = true;
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    [RelayCommand]
    private void Run(PaletteCommand? command)
    {
        command ??= Selected;
        if (command is null)
        {
            return;
        }

        IsOpen = false;
        command.Execute();
    }

    public void MoveSelection(int delta)
    {
        if (Results.Count == 0)
        {
            return;
        }

        var index = Selected is null ? -1 : Results.IndexOf(Selected);
        Selected = Results[(index + delta + Results.Count) % Results.Count];
    }

    partial void OnQueryChanged(string value) => Refresh();

    private void Refresh()
    {
        var all = _shell.AllNav
            .Select(n => new PaletteCommand(Loc.Format("Palette.GoTo", n.Title), n.Icon, string.Empty, () => _shell.Navigate(n.Key)))
            .Append(new PaletteCommand(Loc.Get("Shell.Lock"), "lock", "Ctrl+L", () => _shell.LockCommand.Execute(null)));

        var terms = Query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Results.Clear();
        foreach (var command in all.Where(c => terms.All(t => c.Title.Contains(t, StringComparison.CurrentCultureIgnoreCase))))
        {
            Results.Add(command);
        }

        Selected = Results.FirstOrDefault();
        OnPropertyChanged(nameof(HasNoResults));
    }
}
