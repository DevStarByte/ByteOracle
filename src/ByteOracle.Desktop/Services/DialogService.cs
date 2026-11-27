using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ByteOracle.Desktop.Services;

/// <summary>A pending confirmation shown as an overlay in the shell.</summary>
public sealed partial class ConfirmRequest(string title, string message, string confirmLabel, bool isDanger) : ObservableObject
{
    private readonly TaskCompletionSource<bool> _result = new();

    public string Title { get; } = title;

    public string Message { get; } = message;

    public string ConfirmLabel { get; } = confirmLabel;

    public bool IsDanger { get; } = isDanger;

    public Task<bool> Result => _result.Task;

    [RelayCommand]
    private void Confirm() => _result.TrySetResult(true);

    [RelayCommand]
    private void Cancel() => _result.TrySetResult(false);
}

/// <summary>In-window confirmation dialogs (no native popups, consistent styling).</summary>
public sealed partial class DialogService : ObservableObject
{
    [ObservableProperty]
    private ConfirmRequest? _current;

    public async Task<bool> ConfirmAsync(string title, string message, string confirmLabel, bool isDanger = false)
    {
        Current?.CancelCommand.Execute(null);
        var request = new ConfirmRequest(title, message, confirmLabel, isDanger);
        Current = request;
        try
        {
            return await request.Result;
        }
        finally
        {
            if (ReferenceEquals(Current, request))
            {
                Current = null;
            }
        }
    }
}
