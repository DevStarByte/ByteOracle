using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ByteOracle.Desktop.ViewModels.Records;

namespace ByteOracle.Desktop.Views.Records;

public sealed partial class DossiersView : UserControl
{
    public DossiersView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is DossiersViewModel vm)
            {
                vm.FocusTitle = () => Dispatcher.UIThread.Post(FocusTitle, DispatcherPriority.Loaded);
            }
        };
    }

    /// <summary>After "New dossier": focus the title with its placeholder text selected, ready to overwrite.</summary>
    private void FocusTitle()
    {
        if (this.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t => t.Name == "TitleBox") is { } box)
        {
            box.Focus();
            box.SelectAll();
        }
    }
}
