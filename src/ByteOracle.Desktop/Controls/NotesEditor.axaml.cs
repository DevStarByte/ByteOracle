using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using ByteOracle.Desktop.Localization;
using ByteOracle.Editor.Model;
using ByteOracle.Editor.View;

namespace ByteOracle.Desktop.Controls;

/// <summary>Toolbar-equipped rich-text editor. Bind <see cref="Document"/> two-way.</summary>
public sealed partial class NotesEditor : UserControl
{
    public static readonly StyledProperty<MentionProvider?> MentionProviderProperty =
        AvaloniaProperty.Register<NotesEditor, MentionProvider?>(nameof(MentionProvider));

    public static readonly StyledProperty<INoteImages?> NoteImagesProperty =
        AvaloniaProperty.Register<NotesEditor, INoteImages?>(nameof(NoteImages));

    public static readonly StyledProperty<EditorDocument> DocumentProperty =
        AvaloniaProperty.Register<NotesEditor, EditorDocument>(nameof(Document), EditorDocument.Empty, defaultBindingMode: BindingMode.TwoWay);

    private static readonly (string Type, string Key)[] BlockTypes =
    [
        (BlockType.Paragraph, "Editor.Text"),
        (BlockType.Heading1, "Editor.Heading1"),
        (BlockType.Heading2, "Editor.Heading2"),
        (BlockType.Heading3, "Editor.Heading3"),
    ];

    private bool _updatingToolbar;

    public NotesEditor()
    {
        InitializeComponent();

        Editor.Bind(EditorView.DocumentProperty, new Binding(nameof(Document)) { Source = this, Mode = BindingMode.TwoWay });
        Editor.Bind(EditorView.MentionProviderProperty, new Binding(nameof(MentionProvider)) { Source = this });
        Editor.FormatStateChanged += (_, state) => UpdateToolbar(state);

        FillBlockTypes();
        Loc.Instance.CultureChanged += (_, _) => FillBlockTypes();
        BlockTypeBox.SelectionChanged += (_, _) =>
        {
            if (!_updatingToolbar && BlockTypeBox.SelectedIndex >= 0)
            {
                var type = BlockTypes[BlockTypeBox.SelectedIndex].Type;
                if (Editor.FormatState.BlockType != type)
                {
                    Editor.ToggleBlockType(type);
                }

                Editor.Focus();
            }
        };

        Wire(BulletButton, () => Editor.ToggleBlockType(BlockType.BulletItem));
        Wire(NumberedButton, () => Editor.ToggleBlockType(BlockType.NumberedItem));
        Wire(CheckButton, () => Editor.ToggleBlockType(BlockType.CheckItem));
        Wire(QuoteButton, () => Editor.ToggleBlockType(BlockType.Quote));
        Wire(BoldButton, () => Editor.ToggleMark(Mark.Bold));
        Wire(ItalicButton, () => Editor.ToggleMark(Mark.Italic));
        Wire(UnderlineButton, () => Editor.ToggleMark(Mark.Underline));
        Wire(StrikeButton, () => Editor.ToggleMark(Mark.Strike));
        Wire(CodeButton, () => Editor.ToggleMark(Mark.Code));
        Wire(HighlightButton, () => Editor.ToggleMark(Mark.Highlight));
        DividerButton.Click += (_, _) =>
        {
            Editor.InsertDivider();
            Editor.Focus();
        };
        TableButton.Click += (_, _) => Editor.InsertTable();
        ImageFlyout.Opening += (_, _) =>
        {
            var images = NoteImages?.NoteImageChoices.ToList() ?? [];
            ImageChoices.ItemsSource = images;
            NoImages.IsVisible = images.Count == 0;
            ImageFromFile.IsVisible = NoteImages is not null;
        };
        ImageFromFile.Click += async (_, _) =>
        {
            ImageFlyout.Hide();
            if (NoteImages is { } images && await images.AttachImageForNotesAsync() is { } added)
            {
                Editor.InsertImage(added.Id, added.Title);
            }
        };
        Editor.ImageLoader = id => NoteImages?.LoadNoteImageAsync(id) ?? Task.FromResult<Avalonia.Media.IImage?>(null);
        Editor.ImageActivated += async (_, id) =>
        {
            if (NoteImages is { } images)
            {
                await images.OpenNoteImageAsync(id);
            }
        };
        UndoButton.Click += (_, _) => Editor.Undo();
        RedoButton.Click += (_, _) => Editor.Redo();

        LinkFlyout.Opened += (_, _) =>
        {
            LinkError.IsVisible = false;
            LinkBox.Text = Editor.LinkAtSelection() ?? string.Empty;
            LinkBox.Focus();
        };
        LinkFlyout.Closed += (_, _) =>
        {
            LinkButton.IsChecked = Editor.FormatState.Link;
            Editor.Focus();
        };
        LinkApply.Click += (_, _) => ApplyLink();
        LinkBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                ApplyLink();
                e.Handled = true;
            }
        };
        LinkRemove.Click += (_, _) =>
        {
            Editor.SetLink(null);
            LinkFlyout.Hide();
        };

        UpdateToolbar(Editor.FormatState);
    }

    private Flyout LinkFlyout => (Flyout)LinkButton.Flyout!;

    private Flyout ImageFlyout => (Flyout)ImageButton.Flyout!;

    /// <summary>Source of pictures for image blocks (the record's attachments).</summary>
    public INoteImages? NoteImages
    {
        get => GetValue(NoteImagesProperty);
        set => SetValue(NoteImagesProperty, value);
    }

    /// <summary>The underlying editor (for tests and focus handling).</summary>
    public EditorView EditorControl => Editor;

    private void OnImageChosen(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is Control { DataContext: ViewModels.Records.MediaItem item })
        {
            ImageFlyout.Hide();
            Editor.InsertImage(item.Id, item.Title);
            Editor.Focus();
        }
    }

    /// <summary>Record lookup for @-mentions.</summary>
    public MentionProvider? MentionProvider
    {
        get => GetValue(MentionProviderProperty);
        set => SetValue(MentionProviderProperty, value);
    }

    public EditorDocument Document
    {
        get => GetValue(DocumentProperty);
        set => SetValue(DocumentProperty, value);
    }

    /// <summary>Puts the caret into the editor (e.g. after creating a new record).</summary>
    public void FocusEditor() => Editor.Focus();

    private void ApplyLink()
    {
        var url = LinkBox.Text?.Trim() ?? string.Empty;
        if (url.Length > 0 && !url.Contains("://", StringComparison.Ordinal) && !url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
        {
            url = "https://" + url;
        }

        if (url.Length == 0 || !Editor.SetLink(url))
        {
            LinkError.IsVisible = true;
            return;
        }

        LinkFlyout.Hide();
    }

    private void Wire(ToggleButton button, Action action) =>
        button.Click += (_, _) =>
        {
            action();
            UpdateToolbar(Editor.FormatState);
            Editor.Focus();
        };

    private void FillBlockTypes()
    {
        _updatingToolbar = true;
        var selected = BlockTypeBox.SelectedIndex;
        BlockTypeBox.ItemsSource = BlockTypes.Select(t => Loc.Get(t.Key)).ToList();
        BlockTypeBox.SelectedIndex = selected < 0 ? 0 : selected;
        _updatingToolbar = false;
    }

    private void UpdateToolbar(EditorFormatState state)
    {
        _updatingToolbar = true;
        var index = Array.FindIndex(BlockTypes, t => t.Type == state.BlockType);
        BlockTypeBox.SelectedIndex = index;
        BulletButton.IsChecked = state.BlockType == BlockType.BulletItem;
        NumberedButton.IsChecked = state.BlockType == BlockType.NumberedItem;
        CheckButton.IsChecked = state.BlockType == BlockType.CheckItem;
        QuoteButton.IsChecked = state.BlockType == BlockType.Quote;
        BoldButton.IsChecked = state.Bold;
        ItalicButton.IsChecked = state.Italic;
        UnderlineButton.IsChecked = state.Underline;
        StrikeButton.IsChecked = state.Strike;
        CodeButton.IsChecked = state.Code;
        HighlightButton.IsChecked = state.Highlight;
        LinkButton.IsChecked = state.Link;
        LinkButton.IsEnabled = state.HasSelection || state.Link;
        UndoButton.IsEnabled = state.CanUndo;
        RedoButton.IsEnabled = state.CanRedo;
        _updatingToolbar = false;
    }
}
