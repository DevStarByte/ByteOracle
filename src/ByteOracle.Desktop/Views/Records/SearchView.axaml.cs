using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using ByteOracle.Desktop.ViewModels.Records;

namespace ByteOracle.Desktop.Views.Records;

public sealed partial class SearchView : UserControl
{
    public SearchView()
    {
        InitializeComponent();
        AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => QueryBox.Focus(), DispatcherPriority.Loaded);

        // Click or Enter opens a result; Down moves from the query into the results.
        ResultList.Tapped += (_, _) => OpenSelected();
        ResultList.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                OpenSelected();
                e.Handled = true;
            }
        };
        QueryBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Down && ResultList.ItemCount > 0)
            {
                ResultList.SelectedIndex = 0;
                ResultList.ContainerFromIndex(0)?.Focus();
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && ResultList.ItemCount > 0)
            {
                ResultList.SelectedIndex = 0;
                OpenSelected();
                e.Handled = true;
            }
        };
    }

    private void OpenSelected()
    {
        if (DataContext is SearchViewModel vm && ResultList.SelectedItem is SearchRow row)
        {
            vm.OpenCommand.Execute(row);
        }
    }
}
