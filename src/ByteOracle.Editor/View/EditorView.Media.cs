using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ByteOracle.Editor.Model;

namespace ByteOracle.Editor.View;

/// <summary>Loads the picture of an image block (a vault file); null when it cannot be shown.</summary>
public delegate Task<IImage?> EditorImageLoader(Guid fileId);

/// <summary>Editor v3: image blocks and tables. Cells are edited in a text box placed over the cell.</summary>
public sealed partial class EditorView
{
    public static readonly StyledProperty<EditorImageLoader?> ImageLoaderProperty =
        AvaloniaProperty.Register<EditorView, EditorImageLoader?>(nameof(ImageLoader));

    private const double MaxImageHeight = 460;
    private const double PlaceholderHeight = 120;
    private const double CaptionHeight = 22;
    private const double ToolbarHeight = 24;
    private const double CellPadX = 8;
    private const double CellPadY = 6;

    private readonly Dictionary<Guid, IImage?> _images = [];
    private readonly HashSet<Guid> _loadingImages = [];
    private readonly Dictionary<string, TableInfo> _tables = [];
    private TextBox? _cellBox;
    private (string BlockId, int Row, int Column)? _editingCell;

    /// <summary>An image in the notes was double-clicked (to open it in a viewer).</summary>
    public event EventHandler<Guid>? ImageActivated;

    public EditorImageLoader? ImageLoader { get => GetValue(ImageLoaderProperty); set => SetValue(ImageLoaderProperty, value); }

    /// <summary>True while a table cell is being edited.</summary>
    public bool IsEditingCell => _editingCell is not null;

    /// <summary>Inserts a picture (a vault file) below the current block.</summary>
    public void InsertImage(Guid fileId, string caption)
    {
        if (!IsReadOnly)
        {
            Apply(EditorOps.InsertImage(_doc, _selection, fileId, caption), null);
        }
    }

    /// <summary>Inserts an empty table below the current block and starts editing its first cell.</summary>
    public void InsertTable(int rows = 3, int columns = 3)
    {
        if (IsReadOnly)
        {
            return;
        }

        Apply(EditorOps.InsertTable(_doc, _selection, rows, columns), null);
        var table = _doc.Blocks.LastOrDefault(b => b.Type == BlockType.Table && _doc.Blocks.IndexOf(b) <= _selection.Focus.Block);
        if (table is not null)
        {
            Dispatcher.UIThread.Post(() => OpenCellEditor(table.Id, 0, 0), DispatcherPriority.Background);
        }
    }

    /// <summary>Types text into the open cell editor (for tests and automation).</summary>
    public void SetEditingCellText(string text)
    {
        if (_cellBox is not null && _editingCell is not null)
        {
            _cellBox.Text = text;
        }
    }

    /// <summary>Opens the editor for a cell of the table with id <paramref name="blockId"/>.</summary>
    public void OpenCellEditor(string blockId, int row, int column)
    {
        if (IsReadOnly || _doc.Blocks.FirstOrDefault(b => b.Id == blockId) is not { Type: BlockType.Table } block)
        {
            return;
        }

        CommitCellEditor();
        var cells = TableBlock.CellsOf(block);
        row = Math.Clamp(row, 0, cells.Count - 1);
        column = Math.Clamp(column, 0, cells[0].Count - 1);
        var box = _cellBox ??= CreateCellBox();
        _editingCell = (blockId, row, column);
        box.Text = cells[row][column];
        box.FontSize = BaseFontSize * 0.95;
        box.IsVisible = true;
        InvalidateArrange();
        InvalidateVisual();
        Dispatcher.UIThread.Post(() =>
        {
            box.Focus();
            box.SelectAll();
        });
    }

    /// <summary>Writes the cell being edited into the document (one undo step) and closes the cell editor.</summary>
    public void CloseCellEditor(bool commit = true)
    {
        if (commit)
        {
            CommitCellEditor();
        }

        _editingCell = null;
        if (_cellBox is not null)
        {
            _cellBox.IsVisible = false;
        }

        InvalidateVisual();
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var size = base.ArrangeOverride(finalSize);
        if (_cellBox is not null)
        {
            _cellBox.Arrange(_editingCell is { } cell && CellRect(cell.BlockId, cell.Row, cell.Column) is { } rect ? rect : default);
        }

        return size;
    }

    private bool FromCellEditor(RoutedEventArgs e) =>
        _cellBox is not null && e.Source is Visual source && (ReferenceEquals(source, _cellBox) || _cellBox.IsVisualAncestorOf(source));

    private TextBox CreateCellBox()
    {
        var box = new TextBox
        {
            IsVisible = false,
            AcceptsReturn = false,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 0,
            MinWidth = 0,
            Padding = new Thickness(CellPadX - 1, CellPadY - 1),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(0),
            VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Top,
        };
        box.Bind(TextBox.FontFamilyProperty, this.GetObservable(BodyFontProperty));
        box.Bind(TextBox.ForegroundProperty, this.GetObservable(TextBrushProperty));
        box.Bind(TextBox.BackgroundProperty, this.GetObservable(PopupBackgroundProperty));
        box.Bind(TextBox.BorderBrushProperty, this.GetObservable(AccentBrushProperty));
        box.AddHandler(KeyDownEvent, OnCellKeyDown, RoutingStrategies.Tunnel);
        box.LostFocus += (_, _) =>
        {
            // Clicking elsewhere ends editing; moving to another cell (which reuses this box) does not.
            var editing = _editingCell;
            Dispatcher.UIThread.Post(() =>
            {
                if (editing is not null && _editingCell == editing && _cellBox is { IsFocused: false, IsKeyboardFocusWithin: false })
                {
                    CloseCellEditor();
                }
            });
        };
        LogicalChildren.Add(box);
        VisualChildren.Add(box);
        return box;
    }

    private void OnCellKeyDown(object? sender, KeyEventArgs e)
    {
        if (_editingCell is not { } cell)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Tab:
                {
                    // Tab moves to the next cell (a new row after the last one); Shift+Tab goes back.
                    CommitCellEditor();
                    var block = _doc.Blocks.FirstOrDefault(b => b.Id == cell.BlockId);
                    if (block is null)
                    {
                        break;
                    }

                    var cells = TableBlock.CellsOf(block);
                    var columns = cells[0].Count;
                    var index = (cell.Row * columns) + cell.Column + (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? -1 : 1);
                    if (index >= cells.Count * columns)
                    {
                        cells.Add([.. Enumerable.Repeat(string.Empty, columns)]);
                        Apply(EditorOps.SetTableCells(_doc, _selection, cell.BlockId, cells), null);
                    }

                    index = Math.Max(0, index);
                    OpenCellEditor(cell.BlockId, index / columns, index % columns);
                    break;
                }

            case Key.Enter:
            case Key.Escape:
                CloseCellEditor(commit: e.Key == Key.Enter);
                Focus();
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private void CommitCellEditor()
    {
        if (_editingCell is not { } cell || _cellBox is null)
        {
            return;
        }

        var block = _doc.Blocks.FirstOrDefault(b => b.Id == cell.BlockId);
        if (block is null)
        {
            return;
        }

        var cells = TableBlock.CellsOf(block);
        if (cell.Row >= cells.Count || cell.Column >= cells[0].Count)
        {
            return;
        }

        var text = (_cellBox.Text ?? string.Empty).Replace("\r", string.Empty, StringComparison.Ordinal).Replace('\n', ' ');
        if (cells[cell.Row][cell.Column] == text)
        {
            return;
        }

        cells[cell.Row][cell.Column] = text;
        Apply(EditorOps.SetTableCells(_doc, _selection, cell.BlockId, cells), null);
    }

    // ------------------------------------------------------------------ layout

    private double VoidHeight(Block block, double width, double left) => block.Type switch
    {
        BlockType.Image => ImageSize(block, width - left).Height + CaptionHeight + 6,
        BlockType.Table => LayoutTable(block, width - left - 2),
        _ => 20,
    };

    private Size ImageSize(Block block, double available)
    {
        available = Math.Max(60, available - 4);
        if (ImageBlock.FileOf(block) is not { } fileId)
        {
            return new Size(available, PlaceholderHeight);
        }

        if (!_images.TryGetValue(fileId, out var image))
        {
            RequestImage(fileId);
            return new Size(available, PlaceholderHeight);
        }

        if (image is null || image.Size.Width <= 0 || image.Size.Height <= 0)
        {
            return new Size(available, PlaceholderHeight * 0.6);
        }

        var w = Math.Min(available, image.Size.Width);
        var h = w * image.Size.Height / image.Size.Width;
        if (h > MaxImageHeight)
        {
            h = MaxImageHeight;
            w = h * image.Size.Width / image.Size.Height;
        }

        return new Size(w, h);
    }

    private void RequestImage(Guid fileId)
    {
        if (ImageLoader is not { } loader || !_loadingImages.Add(fileId))
        {
            return;
        }

        Dispatcher.UIThread.Post(async () =>
        {
            IImage? image = null;
            try
            {
                image = await loader(fileId);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                image = null; // missing or unreadable file: shown as a placeholder
            }

            _images[fileId] = image;
            _loadingImages.Remove(fileId);
            InvalidateMeasure();
            InvalidateVisual();
        });
    }

    /// <summary>Lays out a table (cell text, row heights, toolbar) and returns its height.</summary>
    private double LayoutTable(Block block, double width)
    {
        var cells = TableBlock.CellsOf(block);
        var columns = cells[0].Count;
        var colWidth = Math.Max(48, width / columns);
        var fontSize = BaseFontSize * 0.95;
        var body = new Typeface(BodyFont);
        var header = new Typeface(BodyFont, FontStyle.Normal, FontWeight.SemiBold);
        var layouts = new List<List<Avalonia.Media.TextFormatting.TextLayout>>();
        var heights = new List<double>();
        for (var r = 0; r < cells.Count; r++)
        {
            var row = new List<Avalonia.Media.TextFormatting.TextLayout>();
            var height = 0.0;
            for (var c = 0; c < columns; c++)
            {
                var layout = new Avalonia.Media.TextFormatting.TextLayout(cells[r][c], r == 0 ? header : body, fontSize, TextBrush,
                    textWrapping: TextWrapping.Wrap, maxWidth: Math.Max(10, colWidth - (2 * CellPadX)));
                row.Add(layout);
                height = Math.Max(height, layout.Height);
            }

            layouts.Add(row);
            heights.Add(Math.Max(fontSize * 1.4, height) + (2 * CellPadY));
        }

        var buttons = new List<(string Action, Rect Rect, string Label)>();
        if (!IsReadOnly)
        {
            var x = 0.0;
            foreach (var (action, label) in new[] { ("addRow", "+ Row"), ("addColumn", "+ Column"), ("removeRow", "− Row"), ("removeColumn", "− Column") })
            {
                var text = new Avalonia.Media.TextFormatting.TextLayout(label, body, BaseFontSize * 0.8, MutedBrush);
                buttons.Add((action, new Rect(x, 0, text.Width + 14, ToolbarHeight - 4), label));
                x += text.Width + 18;
            }
        }

        _tables[block.Id] = new TableInfo(colWidth, heights, layouts, buttons);
        return heights.Sum() + (IsReadOnly ? 0 : ToolbarHeight + 4) + 2;
    }

    private Rect? CellRect(string blockId, int row, int column)
    {
        var visual = _visuals.FirstOrDefault(v => v.Block.Id == blockId);
        if (visual is null || !_tables.TryGetValue(blockId, out var info) || row >= info.RowHeights.Count)
        {
            return null;
        }

        var y = visual.Bounds.Y + 1 + info.RowHeights.Take(row).Sum();
        return new Rect(visual.Origin.X + 1 + (column * info.ColumnWidth), y, info.ColumnWidth, info.RowHeights[row]);
    }

    // ------------------------------------------------------------------ rendering

    private bool DrawMediaBlock(DrawingContext context, BlockVisual visual)
    {
        switch (visual.Block.Type)
        {
            case BlockType.Image:
                DrawImage(context, visual);
                return true;
            case BlockType.Table:
                DrawTable(context, visual);
                return true;
            default:
                return false;
        }
    }

    private void DrawImage(DrawingContext context, BlockVisual visual)
    {
        var block = visual.Block;
        var size = ImageSize(block, Bounds.Width - visual.Origin.X);
        var rect = new Rect(visual.Origin.X, visual.Bounds.Y, size.Width, size.Height);
        var selected = _selection.Focus.Block == visual.Index && IsFocused;
        if (ImageBlock.FileOf(block) is { } id && _images.GetValueOrDefault(id) is { } image)
        {
            context.DrawImage(image, new Rect(image.Size), rect);
        }
        else
        {
            context.FillRectangle(CodeBackground, rect);
            var label = new Avalonia.Media.TextFormatting.TextLayout(
                _loadingImages.Count > 0 || (ImageBlock.FileOf(block) is { } f && !_images.ContainsKey(f)) ? "…" : "⌧",
                new Typeface(MonoFont), BaseFontSize, MutedBrush);
            label.Draw(context, new Point(rect.Center.X - (label.Width / 2), rect.Center.Y - (label.Height / 2)));
        }

        context.DrawRectangle(null, new Pen(selected ? AccentBrush : MutedBrush, selected ? 1.5 : 0.6), rect);
        var caption = ImageBlock.CaptionOf(block);
        if (caption.Length > 0)
        {
            var text = new Avalonia.Media.TextFormatting.TextLayout(caption, new Typeface(BodyFont, FontStyle.Italic), BaseFontSize * 0.82, MutedBrush,
                maxWidth: Math.Max(40, size.Width), maxLines: 1, textTrimming: TextTrimming.CharacterEllipsis);
            text.Draw(context, new Point(rect.X, rect.Bottom + 4));
        }
    }

    private void DrawTable(DrawingContext context, BlockVisual visual)
    {
        if (!_tables.TryGetValue(visual.Block.Id, out var info))
        {
            return;
        }

        var x0 = visual.Origin.X + 1;
        var y0 = visual.Bounds.Y + 1;
        var width = info.ColumnWidth * info.Cells[0].Count;
        var height = info.RowHeights.Sum();
        var grid = new Pen(MutedBrush, 0.6);
        context.FillRectangle(CodeBackground, new Rect(x0, y0, width, info.RowHeights[0]));

        var y = y0;
        for (var r = 0; r < info.Cells.Count; r++)
        {
            for (var c = 0; c < info.Cells[r].Count; c++)
            {
                info.Cells[r][c].Draw(context, new Point(x0 + (c * info.ColumnWidth) + CellPadX, y + CellPadY));
            }

            y += info.RowHeights[r];
            if (r < info.Cells.Count - 1)
            {
                context.DrawLine(grid, new Point(x0, y), new Point(x0 + width, y));
            }
        }

        for (var c = 1; c < info.Cells[0].Count; c++)
        {
            context.DrawLine(grid, new Point(x0 + (c * info.ColumnWidth), y0), new Point(x0 + (c * info.ColumnWidth), y0 + height));
        }

        var selected = _selection.Focus.Block == visual.Index && IsFocused;
        context.DrawRectangle(null, new Pen(selected ? AccentBrush : MutedBrush, selected ? 1.4 : 0.9), new Rect(x0, y0, width, height));

        foreach (var (_, rect, label) in info.Buttons)
        {
            var r = rect.Translate(new Vector(x0, y0 + height + 4));
            context.DrawRectangle(null, new Pen(MutedBrush, 0.5), r);
            var text = new Avalonia.Media.TextFormatting.TextLayout(label, new Typeface(BodyFont), BaseFontSize * 0.8, MutedBrush);
            text.Draw(context, new Point(r.X + 7, r.Y + ((r.Height - text.Height) / 2)));
        }
    }

    // ------------------------------------------------------------------ pointer

    /// <summary>Clicks on table cells, table buttons and images. Returns true when handled.</summary>
    private bool HandleMediaPointer(Point point, int clickCount)
    {
        var visual = _visuals.FirstOrDefault(v => v.Bounds.Contains(point) && v.Block.Type is BlockType.Image or BlockType.Table);
        if (visual is null)
        {
            if (_editingCell is not null)
            {
                CloseCellEditor();
            }

            return false;
        }

        if (visual.Block.Type == BlockType.Image)
        {
            if (clickCount >= 2 && ImageBlock.FileOf(visual.Block) is { } fileId)
            {
                ImageActivated?.Invoke(this, fileId);
                return true;
            }

            return false;
        }

        if (IsReadOnly || !_tables.TryGetValue(visual.Block.Id, out var info))
        {
            return false;
        }

        var x0 = visual.Origin.X + 1;
        var y0 = visual.Bounds.Y + 1;
        var height = info.RowHeights.Sum();
        foreach (var (action, rect, _) in info.Buttons)
        {
            if (rect.Translate(new Vector(x0, y0 + height + 4)).Contains(point))
            {
                CloseCellEditor();
                ApplyTableAction(visual.Block.Id, action);
                return true;
            }
        }

        var column = (int)((point.X - x0) / info.ColumnWidth);
        if (point.Y < y0 + height && column >= 0 && column < info.Cells[0].Count)
        {
            var row = 0;
            var y = y0;
            while (row < info.RowHeights.Count - 1 && point.Y > y + info.RowHeights[row])
            {
                y += info.RowHeights[row];
                row++;
            }

            SetSelection(DocSelection.Caret(visual.Index, 0));
            OpenCellEditor(visual.Block.Id, row, column);
            return true;
        }

        return false;
    }

    private void ApplyTableAction(string blockId, string action)
    {
        if (_doc.Blocks.FirstOrDefault(b => b.Id == blockId) is not { } block)
        {
            return;
        }

        var cells = TableBlock.CellsOf(block);
        var columns = cells[0].Count;
        switch (action)
        {
            case "addRow" when cells.Count < TableBlock.MaxRows:
                cells.Add([.. Enumerable.Repeat(string.Empty, columns)]);
                break;
            case "addColumn" when columns < TableBlock.MaxColumns:
                cells.ForEach(r => r.Add(string.Empty));
                break;
            case "removeRow" when cells.Count > 1:
                cells.RemoveAt(cells.Count - 1);
                break;
            case "removeColumn" when columns > 1:
                cells.ForEach(r => r.RemoveAt(r.Count - 1));
                break;
            default:
                return;
        }

        Apply(EditorOps.SetTableCells(_doc, _selection, blockId, cells), null);
    }

    private sealed record TableInfo(
        double ColumnWidth,
        List<double> RowHeights,
        List<List<Avalonia.Media.TextFormatting.TextLayout>> Cells,
        List<(string Action, Rect Rect, string Label)> Buttons);
}
