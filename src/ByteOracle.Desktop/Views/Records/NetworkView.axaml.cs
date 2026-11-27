using Avalonia.Controls;
using ByteOracle.Desktop.Services;
using ByteOracle.Desktop.ViewModels.Records;

namespace ByteOracle.Desktop.Views.Records;

public sealed partial class NetworkView : UserControl
{
    public NetworkView()
    {
        InitializeComponent();
        Graph.AnimateLayout = !MotionPreference.Reduced;
        MotionPreference.Changed += (_, _) => Graph.AnimateLayout = !MotionPreference.Reduced;
        Graph.NodeActivated += (_, id) => (DataContext as NetworkViewModel)?.ExpandCommand.Execute(id);
        FitButton.Click += (_, _) => Graph.FitToView();
    }
}
