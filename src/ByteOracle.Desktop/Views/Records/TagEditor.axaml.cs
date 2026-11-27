using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using ByteOracle.Desktop.ViewModels.Records;

namespace ByteOracle.Desktop.Views.Records;

public sealed partial class TagEditor : UserControl
{
    public TagEditor()
    {
        InitializeComponent();

        // Enter or comma adds the tag; handled on tunnel so the dropdown's own Enter handling runs after.
        TagInput.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key is Key.Enter or Key.OemComma && DataContext is RecordDetailViewModel vm)
            {
                vm.NewTag = TagInput.Text ?? string.Empty;
                vm.AddTagCommand.Execute(null);
                TagInput.Text = string.Empty;
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);
    }
}
