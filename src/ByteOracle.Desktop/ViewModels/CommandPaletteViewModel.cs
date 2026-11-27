using System.Collections.ObjectModel;
using Avalonia.Threading;
using ByteOracle.Application.Search;
using ByteOracle.Desktop.Services;
using ByteOracle.Domain.Objects;
using ByteOracle.Desktop.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ByteOracle.Desktop.ViewModels;

public sealed record PaletteCommand(string Title, string Icon, string Hint, Action Execute);

/// <summary>
/// Ctrl+K overlay: navigation and vault commands, plus matching records once two characters are typed.
/// </summary>
public sealed partial class CommandPaletteViewModel : ViewModelBase
{
    private readonly ShellViewModel _shell;
    private readonly ISearchService _search;
    private readonly RecordNavigator _navigator;
    private readonly DispatcherTimer _searchDebounce;
    private int _generation;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _query = string.Empty;

    [ObservableProperty]
    private PaletteCommand? _selected;

    public CommandPaletteViewModel(ShellViewModel shell, ISearchService search, RecordNavigator navigator)
    {
        _shell = shell;
        _search = search;
        _navigator = navigator;
        _searchDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) };
        _searchDebounce.Tick += async (_, _) =>
        {
            _searchDebounce.Stop();
            await AppendRecordsAsync();
        };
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

    private async Task NewRecordAsync(string page)
    {
        _shell.Navigate(page);
        switch (_shell.CurrentPage)
        {
            case Records.DossiersViewModel dossiers:
                await dossiers.CreateCommand.ExecuteAsync(null);
                break;
            case Records.EntitiesViewModel entities:
                await entities.CreateCommand.ExecuteAsync(null);
                break;
        }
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

    partial void OnQueryChanged(string value)
    {
        Refresh();
        _searchDebounce.Stop();
        if (value.Trim().Length >= 2)
        {
            _searchDebounce.Start();
        }
    }

    private async Task AppendRecordsAsync()
    {
        var generation = ++_generation;
        var query = Query;
        IReadOnlyList<SearchHit> hits;
        try
        {
            hits = await _search.SearchAsync(query, SearchScope.All, 6);
        }
        catch (InvalidOperationException)
        {
            return; // vault locked meanwhile
        }

        if (generation != _generation || query != Query || !IsOpen)
        {
            return;
        }

        foreach (var hit in hits)
        {
            var icon = hit.Kind == ObjectKind.Dossier ? "folder-open" : hit.TypeIcon ?? "user";
            Results.Add(new PaletteCommand(hit.Title, icon, hit.RefCode, () => _ = _navigator.OpenAsync(hit.Kind, hit.Id)));
        }

        Selected ??= Results.FirstOrDefault();
        OnPropertyChanged(nameof(HasNoResults));
    }

    private void Refresh()
    {
        var all = _shell.AllNav
            .Select(n => new PaletteCommand(Loc.Format("Palette.GoTo", n.Title), n.Icon, string.Empty, () => _shell.Navigate(n.Key)))
            .Append(new PaletteCommand(Loc.Get("Dossiers.New"), "file-plus", string.Empty, () => _ = NewRecordAsync("Dossiers")))
            .Append(new PaletteCommand(Loc.Get("Entities.New"), "user-plus", string.Empty, () => _ = NewRecordAsync("Entities")))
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
