using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using ByteOracle.Desktop.Services;
using ByteOracle.Desktop.ViewModels.Records;

namespace ByteOracle.Desktop.Views.Records;

public sealed partial class DocumentsView : UserControl
{
    public DocumentsView()
    {
        InitializeComponent();
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => SetDropTarget(false));
        AddHandler(DragDrop.DropEvent, OnDrop);
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        var hasFiles = e.DataTransfer.Contains(DataFormat.File);
        e.DragEffects = hasFiles ? DragDropEffects.Copy : DragDropEffects.None;
        SetDropTarget(hasFiles);
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        SetDropTarget(false);
        if (DataContext is not DocumentsViewModel vm || e.DataTransfer.TryGetFiles() is not { } items)
        {
            return;
        }

        // Folders are skipped; only files are imported.
        var picked = items.OfType<IStorageFile>().Select(f => new PickedFile(f.Name, f.OpenReadAsync)).ToList();
        await vm.ImportFilesAsync(picked);
    }

    private void SetDropTarget(bool value)
    {
        if (DataContext is DocumentsViewModel vm)
        {
            vm.IsDropTarget = value;
        }
    }
}
