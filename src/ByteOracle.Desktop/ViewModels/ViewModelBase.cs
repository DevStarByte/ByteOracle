using CommunityToolkit.Mvvm.ComponentModel;

namespace ByteOracle.Desktop.ViewModels;

public abstract class ViewModelBase : ObservableObject;

/// <summary>A page hosted in the shell's content area.</summary>
public abstract class PageViewModel : ViewModelBase
{
    /// <summary>Called each time the page becomes visible.</summary>
    public virtual Task ActivateAsync() => Task.CompletedTask;
}
