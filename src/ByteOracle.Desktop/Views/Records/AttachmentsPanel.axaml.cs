using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using ByteOracle.Desktop.Services;
using ByteOracle.Desktop.ViewModels.Records;

namespace ByteOracle.Desktop.Views.Records;

public sealed partial class AttachmentsPanel : UserControl
{
    public AttachmentsPanel()
    {
        InitializeComponent();
        AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            var hasFiles = e.DataTransfer.Contains(DataFormat.File);
            e.DragEffects = hasFiles ? DragDropEffects.Copy : DragDropEffects.None;
            if (DataContext is AttachmentsViewModel vm)
            {
                vm.IsDropTarget = hasFiles;
            }

            e.Handled = true;
        });
        AddHandler(DragDrop.DragLeaveEvent, (_, _) =>
        {
            if (DataContext is AttachmentsViewModel vm)
            {
                vm.IsDropTarget = false;
            }
        });
        AddHandler(DragDrop.DropEvent, async (_, e) =>
        {
            if (DataContext is not AttachmentsViewModel vm)
            {
                return;
            }

            vm.IsDropTarget = false;
            e.Handled = true;
            if (e.DataTransfer.TryGetFiles() is { } items)
            {
                await vm.AttachAsync(items.OfType<IStorageFile>().Select(f => new PickedFile(f.Name, f.OpenReadAsync)).ToList());
            }
        });
    }
}
