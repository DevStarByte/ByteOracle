using System.Collections.Immutable;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Input.TextInput;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Styling;
using Avalonia.Threading;
using ByteOracle.Editor.Model;
using TextRun = ByteOracle.Editor.Model.TextRun;

namespace ByteOracle.Editor.View;

/// <summary>
/// Native rich-text editor for ByteOracle documents. Renders blocks with Avalonia's text layout
/// engine and edits through <see cref="EditorOps"/>, so every change is an immutable document
/// snapshot (cheap undo). Host it in a ScrollViewer with horizontal scrolling disabled.
/// </summary>
#pragma warning disable CA1001 // Avalonia controls are not IDisposable; the lookup token is released on detach and when replaced.
public sealed partial class EditorView : Control
#pragma warning restore CA1001
{
    public static readonly StyledProperty<EditorDocument> DocumentProperty =
        AvaloniaProperty.Register<EditorView, EditorDocument>(nameof(Document), EditorDocument.Empty, defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<bool> IsReadOnlyProperty =
        AvaloniaProperty.Register<EditorView, bool>(nameof(IsReadOnly));

    public static readonly StyledProperty<string?> PlaceholderProperty =
        AvaloniaProperty.Register<EditorView, string?>(nameof(Placeholder));

    public static readonly StyledProperty<IBrush> TextBrushProperty =
        AvaloniaProperty.Register<EditorView, IBrush>(nameof(TextBrush), Brushes.White);

    public static readonly StyledProperty<IBrush> MutedBrushProperty =
        AvaloniaProperty.Register<EditorView, IBrush>(nameof(MutedBrush), Brushes.Gray);

    public static readonly StyledProperty<IBrush> AccentBrushProperty =
        AvaloniaProperty.Register<EditorView, IBrush>(nameof(AccentBrush), Brushes.Cyan);

    public static readonly StyledProperty<IBrush> SelectionBrushProperty =
        AvaloniaProperty.Register<EditorView, IBrush>(nameof(SelectionBrush), new SolidColorBrush(Color.FromArgb(90, 0, 229, 255)));

    public static readonly StyledProperty<IBrush> CodeBackgroundProperty =
        AvaloniaProperty.Register<EditorView, IBrush>(nameof(CodeBackground), new SolidColorBrush(Color.FromArgb(255, 22, 32, 43)));

    public static readonly StyledProperty<IBrush> HighlightBrushProperty =
        AvaloniaProperty.Register<EditorView, IBrush>(nameof(HighlightBrush), new SolidColorBrush(Color.FromArgb(70, 245, 165, 36)));

    public static readonly StyledProperty<MentionProvider?> MentionProviderProperty =
        AvaloniaProperty.Register<EditorView, MentionProvider?>(nameof(MentionProvider));

    public static readonly StyledProperty<IBrush> PopupBackgroundProperty =
        AvaloniaProperty.Register<EditorView, IBrush>(nameof(PopupBackground), new SolidColorBrush(Color.FromRgb(22, 32, 43)));

    public static readonly StyledProperty<IBrush> MentionBackgroundProperty =
        AvaloniaProperty.Register<EditorView, IBrush>(nameof(MentionBackground), new SolidColorBrush(Color.FromArgb(38, 0, 229, 255)));

    public static readonly StyledProperty<FontFamily> BodyFontProperty =
        AvaloniaProperty.Register<EditorView, FontFamily>(nameof(BodyFont), FontFamily.Default);

    public static readonly StyledProperty<FontFamily> HeadingFontProperty =
        AvaloniaProperty.Register<EditorView, FontFamily>(nameof(HeadingFont), FontFamily.Default);

    public static readonly StyledProperty<FontFamily> MonoFontProperty =
        AvaloniaProperty.Register<EditorView, FontFamily>(nameof(MonoFont), new FontFamily("monospace"));

    public static readonly StyledProperty<double> BaseFontSizeProperty =
        AvaloniaProperty.Register<EditorView, double>(nameof(BaseFontSize), 14);

    private static readonly string[] BulletGlyphs = ["•", "◦", "▪"];
    private const double ListIndentStep = 24;
    private const double ListMarkerWidth = 24;

    private readonly UndoHistory _history = new();
    private readonly Dictionary<Block, (double Width, TextLayout Layout)> _layoutCache = new(ReferenceEqualityComparer.Instance);
    private readonly List<BlockVisual> _visuals = [];
    private readonly EditorImeClient _ime;
    private readonly DispatcherTimer _caretTimer;
    private readonly Avalonia.Controls.Primitives.Popup _popup;
    private readonly ListBox _mentionList;
    private List<MentionCandidate> _candidates = [];
    private DocPosition? _mentionStart;
    private CancellationTokenSource? _mentionLookup;

    private EditorDocument _doc = EditorDocument.Empty;
    private DocSelection _selection = DocSelection.Caret(0, 0);
    private ImmutableList<Mark>? _pendingMarks;
    private double? _goalX;
    private bool _caretVisible = true;
    private bool _dragging;
    private bool _syncingDocument;
    private string? _preedit;
    private int? _preeditCursor;
    private double _layoutWidth = double.NaN;

    static EditorView()
    {
        FocusableProperty.OverrideDefaultValue<EditorView>(true);
        CursorProperty.OverrideDefaultValue<EditorView>(new Cursor(StandardCursorType.Ibeam));
        AffectsMeasure<EditorView>(BaseFontSizeProperty, BodyFontProperty, HeadingFontProperty, MonoFontProperty);
        AffectsRender<EditorView>(TextBrushProperty, MutedBrushProperty, AccentBrushProperty, SelectionBrushProperty, CodeBackgroundProperty, HighlightBrushProperty, PlaceholderProperty);
    }

    public EditorView()
    {
        _ime = new EditorImeClient(this);
        TextInputOptions.SetMultiline(this, true);
        _caretTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(530) };
        _caretTimer.Tick += (_, _) =>
        {
            _caretVisible = !_caretVisible;
            InvalidateVisual();
        };
        TextInputMethodClientRequested += (_, e) =>
        {
            // Only for the editor itself, not for the table cell box inside it.
            if (!IsReadOnly && ReferenceEquals(e.Source, this))
            {
                e.Client = _ime;
            }
        };

        // @-mention list. Not focusable: keyboard input stays in the editor, which drives the list.
        _mentionList = new ListBox
        {
            Focusable = false,
            MaxHeight = 260,
            MinWidth = 260,
            Background = Brushes.Transparent,
            ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<MentionCandidate>((candidate, _) =>
            {
                var dot = new Avalonia.Controls.Shapes.Ellipse
                {
                    Width = 7,
                    Height = 7,
                    Fill = candidate?.Color is { } c ? new SolidColorBrush(c) : AccentBrush,
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 10, 0),
                };
                var label = new TextBlock { Text = candidate?.Label, Foreground = TextBrush, FontSize = BaseFontSize * 0.95 };
                var detail = new TextBlock { Text = candidate?.Detail, Foreground = MutedBrush, FontSize = BaseFontSize * 0.8, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
                return new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Children = { dot, label, detail } };
            }),
        };
        _mentionList.Tapped += (_, _) => AcceptMention(_mentionList.SelectedIndex);

        // Quiet selection highlight instead of the theme's solid accent fill.
        _mentionList.Styles.Add(new Avalonia.Styling.Style(x => x.OfType<ListBoxItem>().Class(":selected").Template().OfType<Avalonia.Controls.Presenters.ContentPresenter>().Name("PART_ContentPresenter"))
        {
            Setters = { new Avalonia.Styling.Setter(Avalonia.Controls.Presenters.ContentPresenter.BackgroundProperty, new SolidColorBrush(Color.FromArgb(60, 0, 229, 255))) },
        });
        _mentionList.Styles.Add(new Avalonia.Styling.Style(x => x.OfType<ListBoxItem>())
        {
            Setters =
            {
                new Avalonia.Styling.Setter(ListBoxItem.PaddingProperty, new Thickness(10, 6)),
                new Avalonia.Styling.Setter(ListBoxItem.CornerRadiusProperty, new CornerRadius(2)),
            },
        });
        _popup = new Avalonia.Controls.Primitives.Popup
        {
            PlacementTarget = this,
            Placement = PlacementMode.BottomEdgeAlignedLeft,
            VerticalOffset = 4,
            IsLightDismissEnabled = false,
            Child = new Border
            {
                Padding = new Thickness(4),
                BorderThickness = new Thickness(1),
                Child = _mentionList,
            },
        };
        LogicalChildren.Add(_popup);
        VisualChildren.Add(_popup);
    }

    /// <summary>Raised whenever formatting at the caret, selection state or undo availability changes.</summary>
    public event EventHandler<EditorFormatState>? FormatStateChanged;

    public EditorDocument Document
    {
        get => GetValue(DocumentProperty);
        set => SetValue(DocumentProperty, value);
    }

    public bool IsReadOnly
    {
        get => GetValue(IsReadOnlyProperty);
        set => SetValue(IsReadOnlyProperty, value);
    }

    public string? Placeholder
    {
        get => GetValue(PlaceholderProperty);
        set => SetValue(PlaceholderProperty, value);
    }

    public IBrush TextBrush { get => GetValue(TextBrushProperty); set => SetValue(TextBrushProperty, value); }

    public IBrush MutedBrush { get => GetValue(MutedBrushProperty); set => SetValue(MutedBrushProperty, value); }

    public IBrush AccentBrush { get => GetValue(AccentBrushProperty); set => SetValue(AccentBrushProperty, value); }

    public IBrush SelectionBrush { get => GetValue(SelectionBrushProperty); set => SetValue(SelectionBrushProperty, value); }

    public IBrush CodeBackground { get => GetValue(CodeBackgroundProperty); set => SetValue(CodeBackgroundProperty, value); }

    public IBrush HighlightBrush { get => GetValue(HighlightBrushProperty); set => SetValue(HighlightBrushProperty, value); }

    public IBrush MentionBackground { get => GetValue(MentionBackgroundProperty); set => SetValue(MentionBackgroundProperty, value); }

    /// <summary>Enables @-mentions: called with the typed query, returns records to offer.</summary>
    public MentionProvider? MentionProvider { get => GetValue(MentionProviderProperty); set => SetValue(MentionProviderProperty, value); }

    public IBrush PopupBackground { get => GetValue(PopupBackgroundProperty); set => SetValue(PopupBackgroundProperty, value); }

    /// <summary>True while the @-mention list is shown.</summary>
    public bool IsMentionPopupOpen => _popup.IsOpen;

    /// <summary>Records currently offered in the @-mention list.</summary>
    public IReadOnlyList<MentionCandidate> MentionCandidates => _candidates;

    /// <summary>Inserts the candidate at <paramref name="index"/> in place of the typed @-query.</summary>
    public void AcceptMention(int index)
    {
        if (_mentionStart is not { } start || index < 0 || index >= _candidates.Count)
        {
            return;
        }

        var candidate = _candidates[index];
        EndMentionSession();
        Apply(EditorOps.InsertMention(_doc, new DocSelection(start, _selection.Focus), candidate.Id, candidate.Label), null);
    }

    /// <summary>Inserts a horizontal divider below the current block.</summary>
    public void InsertDivider()
    {
        if (!IsReadOnly)
        {
            Apply(EditorOps.InsertDivider(_doc, _selection), null);
        }
    }

    public FontFamily BodyFont { get => GetValue(BodyFontProperty); set => SetValue(BodyFontProperty, value); }

    public FontFamily HeadingFont { get => GetValue(HeadingFontProperty); set => SetValue(HeadingFontProperty, value); }

    public FontFamily MonoFont { get => GetValue(MonoFontProperty); set => SetValue(MonoFontProperty, value); }

    public double BaseFontSize { get => GetValue(BaseFontSizeProperty); set => SetValue(BaseFontSizeProperty, value); }

    public DocSelection Selection => _selection;

    public EditorFormatState FormatState { get; private set; } = EditorFormatState.Default;

    // ------------------------------------------------------------------ public commands (toolbar)

    public void ToggleMark(string markType)
    {
        if (IsReadOnly)
        {
            return;
        }

        if (_selection.IsCollapsed)
        {
            var current = _pendingMarks ?? EditorOps.MarksAt(_doc, _selection.Focus);
            _pendingMarks = current.Any(m => m.Type == markType)
                ? current.RemoveAll(m => m.Type == markType)
                : current.Add(new Mark(markType));

            // A formatting switch ends the current typing burst, so undo steps follow what the user did.
            _history.Break();
            UpdateFormatState();
            return;
        }

        Apply(EditorOps.ToggleMark(_doc, _selection, markType), null);
    }

    public void ToggleBlockType(string blockType)
    {
        if (!IsReadOnly)
        {
            Apply(EditorOps.ToggleBlockType(_doc, _selection, blockType), null);
        }
    }

    /// <summary>Links the selection to <paramref name="url"/>; <c>null</c> removes links. Only http(s) and mailto are accepted.</summary>
    public bool SetLink(string? url)
    {
        if (IsReadOnly || _selection.IsCollapsed)
        {
            return false;
        }

        if (url is not null && !IsSafeLink(url))
        {
            return false;
        }

        Apply(EditorOps.SetLink(_doc, _selection, url), null);
        return true;
    }

    /// <summary>URL of the link at the caret or selection start, if any.</summary>
    public string? LinkAtSelection()
    {
        var pos = _selection.Start;
        var block = _doc.Blocks[pos.Block];
        var (_, right) = EditorOps.Split(block.Inlines, pos.Offset);
        var run = right.FirstOrDefault() as TextRun;
        return run?.Marks.FirstOrDefault(m => m.Type == Mark.Link)?.Value;
    }

    public void Indent(int delta)
    {
        if (!IsReadOnly)
        {
            Apply(EditorOps.Indent(_doc, _selection, delta), null);
        }
    }

    public void Undo()
    {
        if (_history.Undo(new EditResult(_doc, _selection)) is { } previous)
        {
            Commit(previous);
        }
    }

    public void Redo()
    {
        if (_history.Redo(new EditResult(_doc, _selection)) is { } next)
        {
            Commit(next);
        }
    }

    public void SelectAll()
    {
        SetSelection(EditorOps.SelectAll(_doc));
    }

    // ------------------------------------------------------------------ IME support (internal)

    internal string FocusBlockText => _doc.Blocks[_selection.Focus.Block].Text;

    internal (int Start, int End) SelectionInFocusBlock =>
        _selection.Start.Block == _selection.End.Block
            ? (_selection.Start.Offset, _selection.End.Offset)
            : (_selection.Focus.Offset, _selection.Focus.Offset);

    internal Rect CaretRectangle => CaretRect();

    internal void SelectInFocusBlock(int start, int end)
    {
        var block = _selection.Focus.Block;
        var length = _doc.Blocks[block].Length;
        SetSelection(new DocSelection(new DocPosition(block, Math.Clamp(start, 0, length)), new DocPosition(block, Math.Clamp(end, 0, length))));
    }

    internal void SetPreedit(string? text, int? cursor)
    {
        _preedit = string.IsNullOrEmpty(text) ? null : text;
        _preeditCursor = cursor;
        if (_preedit is not null && !_selection.IsCollapsed)
        {
            Apply(EditorOps.DeleteSelection(_doc, _selection), "ime");
        }

        InvalidateMeasure();
        _ime.NotifyCaretMoved();
    }

    // ------------------------------------------------------------------ property sync

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == DocumentProperty && !_syncingDocument)
        {
            // Replaced from outside (a different record was opened): reset history and caret.
            _doc = change.GetNewValue<EditorDocument>() ?? EditorDocument.Empty;
            if (_doc.Blocks.IsEmpty)
            {
                _doc = EditorDocument.Empty;
            }

            _history.Clear();
            _pendingMarks = null;
            _preedit = null;
            CloseCellEditor(commit: false);
            _selection = DocSelection.Caret(EditorOps.Clamp(_doc, _selection.Focus));
            _layoutCache.Clear();
            InvalidateMeasure();
            UpdateFormatState();
        }
    }

    // ------------------------------------------------------------------ layout

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 720 : availableSize.Width;
        if (!width.Equals(_layoutWidth))
        {
            _layoutCache.Clear();
            _layoutWidth = width;
        }

        BuildVisuals(width);
        var height = _visuals.Count > 0 ? _visuals[^1].Bounds.Bottom : 0;
        return new Size(width, Math.Max(height + 4, BaseFontSize * 2));
    }

    private void BuildVisuals(double width)
    {
        _visuals.Clear();
        var y = 2.0;
        var counters = new int[Block.MaxIndent + 1];
        for (var i = 0; i < _doc.Blocks.Count; i++)
        {
            var block = _doc.Blocks[i];
            var style = StyleFor(block);
            y += i == 0 ? 0 : style.SpaceBefore;

            string? marker = null;
            if (block.Type == BlockType.NumberedItem)
            {
                counters[block.Indent]++;
                Array.Clear(counters, block.Indent + 1, counters.Length - block.Indent - 1);
                marker = counters[block.Indent].ToString(CultureInfo.InvariantCulture) + ".";
            }
            else if (BlockType.IsListItem(block.Type))
            {
                Array.Clear(counters, block.Indent + 1, counters.Length - block.Indent - 1);
                if (block.Type == BlockType.BulletItem)
                {
                    marker = BulletGlyphs[block.Indent % BulletGlyphs.Length];
                }
            }
            else
            {
                Array.Clear(counters);
            }

            var left = style.Left;
            if (BlockType.IsListItem(block.Type))
            {
                left += block.Indent * ListIndentStep + ListMarkerWidth;
            }

            if (block.IsVoid)
            {
                var voidHeight = VoidHeight(block, width, left);
                _visuals.Add(new BlockVisual(i, block, null, new Point(left, y), new Rect(0, y, width, voidHeight), marker, style));
                y += voidHeight + style.SpaceAfter;
                continue;
            }

            var textWidth = Math.Max(40, width - left - style.Right);
            var layout = LayoutFor(i, block, textWidth, style);
            var top = y + style.PadTop;
            _visuals.Add(new BlockVisual(i, block, layout, new Point(left, top), new Rect(0, y, width, layout.Height + style.PadTop + style.PadBottom), marker, style));
            y += layout.Height + style.PadTop + style.PadBottom + style.SpaceAfter;
        }
    }

    private TextLayout LayoutFor(int index, Block block, double width, BlockStyle style)
    {
        var hasPreedit = _preedit is not null && index == _selection.Focus.Block;
        if (!hasPreedit && _layoutCache.TryGetValue(block, out var cached) && cached.Width.Equals(width))
        {
            return cached.Layout;
        }

        var plain = PlainProperties(style, style.Foreground ?? TextBrush);
        var runs = new List<(int Start, Avalonia.Media.TextFormatting.TextRun Run)>();
        var position = 0;
        var at = hasPreedit ? _selection.Focus.Offset : -1;

        void Add(Avalonia.Media.TextFormatting.TextRun run)
        {
            runs.Add((position, run));
            position += run.Length;
        }

        void AddText(string text, TextRunProperties props)
        {
            // Insert the IME composition (underlined) at the caret, splitting the run if needed.
            if (at >= position && at <= position + text.Length && _preedit is { } composition)
            {
                var cut = at - position;
                if (cut > 0)
                {
                    Add(new TextCharacters(text[..cut], props));
                }

                Add(new TextCharacters(composition, new GenericTextRunProperties(
                    style.Typeface, style.FontSize, TextDecorations.Underline, TextBrush, null, BaselineAlignment.Baseline, CultureInfo.CurrentCulture)));
                at = -1;
                if (cut < text.Length)
                {
                    Add(new TextCharacters(text[cut..], props));
                }

                return;
            }

            if (text.Length > 0)
            {
                Add(new TextCharacters(text, props));
            }
        }

        foreach (var inline in block.Inlines)
        {
            switch (inline)
            {
                case TextRun run:
                    AddText(run.Text.Replace(EditorOps.SoftBreak, '\n'), run.Marks.IsEmpty ? plain : PropertiesFor(run.Marks, style));
                    break;
                case Mention mention:
                    if (at == position)
                    {
                        AddText(string.Empty, plain);
                    }

                    Add(new MentionRun(mention.Label, new Typeface(style.Typeface.FontFamily, FontStyle.Normal, FontWeight.Medium), style.FontSize,
                        AccentBrush, MentionBackground));
                    break;
                default:
                    if (at == position)
                    {
                        AddText(string.Empty, plain);
                    }

                    Add(new TextCharacters("\u25C7", PlainProperties(style, MutedBrush))); // unknown inline from a newer version
                    break;
            }
        }

        if (at >= position)
        {
            AddText(string.Empty, plain);
        }

        var paragraph = new GenericTextParagraphProperties(plain, TextAlignment.Left, TextWrapping.Wrap, style.LineHeight, 0);
        var layout = new TextLayout(new BlockTextSource(runs, position), paragraph, TextTrimming.None, width, double.PositiveInfinity, 0);

        if (!hasPreedit)
        {
            _layoutCache[block] = (width, layout);
        }

        return layout;
    }

    private GenericTextRunProperties PropertiesFor(ImmutableList<Mark> marks, BlockStyle style)
    {
        var has = (string t) => marks.Any(m => m.Type == t);
        var code = has(Mark.Code);
        var family = code ? MonoFont : style.Typeface.FontFamily;
        var weight = has(Mark.Bold) ? (style.Typeface.Weight >= FontWeight.SemiBold ? FontWeight.Bold : FontWeight.SemiBold) : style.Typeface.Weight;
        var fontStyle = has(Mark.Italic) ? FontStyle.Italic : style.Typeface.Style;
        var decorations = new TextDecorationCollection();
        if (has(Mark.Underline) || has(Mark.Link))
        {
            decorations.AddRange(TextDecorations.Underline);
        }

        if (has(Mark.Strike))
        {
            decorations.AddRange(TextDecorations.Strikethrough);
        }

        var foreground = has(Mark.Link) ? AccentBrush : style.Foreground ?? TextBrush;
        IBrush? background = code ? CodeBackground : has(Mark.Highlight) ? HighlightBrush : null;
        return new GenericTextRunProperties(
            new Typeface(family, fontStyle, weight),
            code ? style.FontSize * 0.92 : style.FontSize,
            decorations.Count > 0 ? decorations : null,
            foreground,
            background,
            BaselineAlignment.Baseline,
            CultureInfo.CurrentCulture);
    }

    private static GenericTextRunProperties PlainProperties(BlockStyle style, IBrush foreground) =>
        new(style.Typeface, style.FontSize, null, foreground, null, BaselineAlignment.Baseline, CultureInfo.CurrentCulture);

    private BlockStyle StyleFor(Block block)
    {
        var size = BaseFontSize;
        var body = new Typeface(BodyFont);
        return block.Type switch
        {
            BlockType.Heading1 => new BlockStyle(new Typeface(HeadingFont, FontStyle.Normal, FontWeight.Bold), size * 2, size * 2.45, size * 1.2, size * 0.5, 0, 0, 0, 0, null),
            BlockType.Heading2 => new BlockStyle(new Typeface(HeadingFont, FontStyle.Normal, FontWeight.SemiBold), size * 1.6, size * 2.0, size * 1.0, size * 0.4, 0, 0, 0, 0, null),
            BlockType.Heading3 => new BlockStyle(new Typeface(HeadingFont, FontStyle.Normal, FontWeight.SemiBold), size * 1.3, size * 1.7, size * 0.8, size * 0.3, 0, 0, 0, 0, null),
            BlockType.Quote => new BlockStyle(new Typeface(BodyFont, FontStyle.Italic), size, size * 1.6, size * 0.3, size * 0.6, 18, 0, 2, 2, MutedBrush),
            BlockType.Code => new BlockStyle(new Typeface(MonoFont), size * 0.92, size * 1.5, size * 0.3, size * 0.6, 14, 14, 10, 10, null),
            _ when BlockType.IsListItem(block.Type) => new BlockStyle(body, size, size * 1.6, 0, size * 0.25, 0, 0, 0, 0, null),
            _ => new BlockStyle(body, size, size * 1.6, size * 0.15, size * 0.55, 0, 0, 0, 0, null),
        };
    }

    // ------------------------------------------------------------------ rendering

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        var focused = IsFocused;

        foreach (var visual in _visuals)
        {
            DrawBlockChrome(context, visual);

            if (focused || !_selection.IsCollapsed)
            {
                foreach (var rect in SelectionRects(visual))
                {
                    context.FillRectangle(SelectionBrush, rect);
                }
            }

            visual.Layout?.Draw(context, visual.Origin);
        }

        if (_doc.IsEmpty && _doc.Blocks.Count == 1 && !string.IsNullOrEmpty(Placeholder) && _preedit is null && _visuals.Count > 0)
        {
            var style = _visuals[0].Style;
            var placeholder = new TextLayout(Placeholder, style.Typeface, style.FontSize, MutedBrush, maxWidth: Math.Max(40, Bounds.Width - 4));
            placeholder.Draw(context, _visuals[0].Origin);
        }

        if (focused && _caretVisible && !IsReadOnly && _selection.IsCollapsed)
        {
            var caret = CaretRect();
            context.FillRectangle(AccentBrush, new Rect(caret.X, caret.Y, 2, caret.Height));
        }
    }

    private void DrawBlockChrome(DrawingContext context, BlockVisual visual)
    {
        var block = visual.Block;
        var style = visual.Style;
        if (DrawMediaBlock(context, visual))
        {
            return;
        }

        if (block.Type == BlockType.Divider)
        {
            var y = visual.Bounds.Y + visual.Bounds.Height / 2;
            context.DrawLine(new Pen(MutedBrush, 1), new Point(0, y), new Point(Bounds.Width, y));
            return;
        }

        var layout = visual.Layout!;
        if (block.Type == BlockType.Quote)
        {
            context.FillRectangle(AccentBrush, new Rect(2, visual.Bounds.Y + style.PadTop, 2, layout.Height));
        }
        else if (block.Type == BlockType.Code)
        {
            context.FillRectangle(CodeBackground, new Rect(0, visual.Bounds.Y, Bounds.Width, visual.Bounds.Height));
        }

        var firstLine = layout.TextLines.Count > 0 ? layout.TextLines[0] : null;
        var baselineY = visual.Origin.Y + (firstLine?.Baseline ?? style.FontSize);
        var markerRight = visual.Origin.X - 8;
        if (block.Type == BlockType.CheckItem)
        {
            var box = CheckBoxRect(visual);
            var isChecked = block.Attributes.TryGetValue("checked", out var value) && value == "true";
            context.DrawRectangle(isChecked ? AccentBrush : null, new Pen(isChecked ? AccentBrush : MutedBrush, 1.2), box);
            if (isChecked)
            {
                var tick = new StreamGeometry();
                using (var g = tick.Open())
                {
                    g.BeginFigure(new Point(box.X + 3, box.Y + box.Height / 2), false);
                    g.LineTo(new Point(box.X + box.Width * 0.42, box.Bottom - 3.5));
                    g.LineTo(new Point(box.Right - 3, box.Y + 3.5));
                    g.EndFigure(false);
                }

                context.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromRgb(0, 22, 26)), 1.6), tick);
            }
        }
        else if (visual.Marker is { } marker)
        {
            var isNumber = block.Type == BlockType.NumberedItem;
            var text = new TextLayout(marker, isNumber ? new Typeface(MonoFont) : style.Typeface, isNumber ? style.FontSize * 0.85 : style.FontSize, isNumber ? MutedBrush : AccentBrush);
            var markerBaseline = text.TextLines.Count > 0 ? text.TextLines[0].Baseline : style.FontSize;
            text.Draw(context, new Point(markerRight - text.Width, baselineY - markerBaseline));
        }
    }

    private static Rect CheckBoxRect(BlockVisual visual)
    {
        var size = Math.Round(visual.Style.FontSize * 0.95);
        var lineHeight = visual.Layout is { TextLines.Count: > 0 } l ? l.TextLines[0].Height : visual.Style.LineHeight;
        return new Rect(visual.Origin.X - ListMarkerWidth + 2, visual.Origin.Y + (lineHeight - size) / 2, size, size);
    }

    private IEnumerable<Rect> SelectionRects(BlockVisual visual)
    {
        if (_selection.IsCollapsed || visual.Layout is null)
        {
            yield break;
        }

        var start = _selection.Start;
        var end = _selection.End;
        if (visual.Index < start.Block || visual.Index > end.Block)
        {
            yield break;
        }

        var from = visual.Index == start.Block ? start.Offset : 0;
        var to = visual.Index == end.Block ? end.Offset : visual.Block.Length;
        if (to > from)
        {
            foreach (var r in visual.Layout.HitTestTextRange(from, to - from))
            {
                yield return r.Translate(visual.Origin);
            }
        }

        if (visual.Index < end.Block)
        {
            // Indicates that the line break is part of the selection.
            var tail = visual.Layout.HitTestTextPosition(visual.Block.Length).Translate(visual.Origin);
            yield return new Rect(tail.X, tail.Y, 6, tail.Height);
        }
    }

    // ------------------------------------------------------------------ geometry

    private Rect CaretRect()
    {
        var visual = _visuals.FirstOrDefault(v => v.Index == _selection.Focus.Block);
        if (visual?.Layout is null)
        {
            return visual is null ? new Rect(0, 0, 2, BaseFontSize * 1.4) : new Rect(visual.Origin.X, visual.Bounds.Y, 2, visual.Bounds.Height);
        }

        var offset = _selection.Focus.Offset + (_preedit is null ? 0 : _preeditCursor ?? _preedit.Length);
        return visual.Layout.HitTestTextPosition(offset).Translate(visual.Origin);
    }

    private DocPosition HitTest(Point point)
    {
        if (_visuals.Count == 0)
        {
            return DocPosition.Start;
        }

        var visual = _visuals.FirstOrDefault(v => point.Y < v.Bounds.Bottom) ?? _visuals[^1];
        if (visual.Layout is null)
        {
            return new DocPosition(visual.Index, 0);
        }

        var local = new Point(point.X - visual.Origin.X, Math.Clamp(point.Y - visual.Origin.Y, 0, Math.Max(0, visual.Layout.Height - 1)));
        var hit = visual.Layout.HitTestPoint(local);
        return new DocPosition(visual.Index, Math.Clamp(hit.TextPosition, 0, visual.Block.Length));
    }

    private DocPosition MoveVertical(DocPosition from, int direction)
    {
        var caret = CaretRectAt(from);
        _goalX ??= caret.X;
        var y = direction < 0 ? caret.Top - 2 : caret.Bottom + 2;
        if (y < 0)
        {
            return DocPosition.Start;
        }

        if (_visuals.Count > 0 && y > _visuals[^1].Bounds.Bottom)
        {
            return EditorOps.EndOf(_doc);
        }

        // Skip the spacing between blocks.
        var target = _visuals.FirstOrDefault(v => direction > 0 ? v.Bounds.Bottom > y && v.Index > from.Block - 1 && v.Bounds.Y + v.Style.PadTop > caret.Bottom - 1 || (v.Bounds.Contains(new Point(1, y))) : v.Bounds.Contains(new Point(1, y)));
        if (direction < 0 && target is null)
        {
            target = _visuals.LastOrDefault(v => v.Bounds.Bottom <= caret.Top + 1);
            if (target?.Layout is not null)
            {
                y = target.Origin.Y + target.Layout.Height - 2;
            }
        }
        else if (direction > 0 && target is not null && target.Layout is not null && y < target.Origin.Y)
        {
            y = target.Origin.Y + 1;
        }

        return target is null ? from : HitTest(new Point(_goalX.Value, y));
    }

    private Rect CaretRectAt(DocPosition position)
    {
        var visual = _visuals.FirstOrDefault(v => v.Index == position.Block);
        return visual?.Layout is null
            ? new Rect(0, visual?.Bounds.Y ?? 0, 2, visual?.Bounds.Height ?? 20)
            : visual.Layout.HitTestTextPosition(position.Offset).Translate(visual.Origin);
    }

    private (int Start, int End) LineBounds(DocPosition position)
    {
        var visual = _visuals.FirstOrDefault(v => v.Index == position.Block);
        if (visual?.Layout is null)
        {
            return (0, 0);
        }

        var lineIndex = visual.Layout.GetLineIndexFromCharacterIndex(position.Offset, false);
        var line = visual.Layout.TextLines[Math.Clamp(lineIndex, 0, visual.Layout.TextLines.Count - 1)];
        var start = line.FirstTextSourceIndex;
        var end = Math.Min(visual.Block.Length, start + line.Length);
        if (end > start && end < visual.Block.Length)
        {
            end--; // stay on this visual line rather than jumping to the start of the next
        }

        return (start, end);
    }

    // ------------------------------------------------------------------ input

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        EndMentionSession();
        _mentionLookup?.Dispose();
        _mentionLookup = null;
        _caretTimer.Stop();
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        if (FromCellEditor(e))
        {
            // A table cell is being edited: no caret in the notes meanwhile.
            _caretTimer.Stop();
            _caretVisible = false;
            InvalidateVisual();
            return;
        }

        _caretVisible = true;
        _caretTimer.Start();
        InvalidateVisual();
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        if (FromCellEditor(e))
        {
            return;
        }

        _caretTimer.Stop();
        _history.Break();
        if (!_mentionList.IsPointerOver)
        {
            EndMentionSession();
        }
        if (_preedit is not null)
        {
            _preedit = null;
            InvalidateMeasure();
        }

        InvalidateVisual();
    }

    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        if (IsReadOnly || string.IsNullOrEmpty(e.Text) || FromCellEditor(e))
        {
            return;
        }

        var text = new string(e.Text.Where(c => !char.IsControl(c) || c == '\t').ToArray());
        if (text.Length == 0)
        {
            return;
        }

        _preedit = null;
        var startsMention = text == "@" && MentionProvider is not null && _mentionStart is null && IsWordStart();
        if (text == " " && EditorOps.TryMarkdownShortcut(_doc, _selection) is { } shortcut)
        {
            Apply(shortcut, null);
        }
        else
        {
            Apply(EditorOps.InsertText(_doc, _selection, text, _pendingMarks), "type");
        }

        if (startsMention)
        {
            _mentionStart = new DocPosition(_selection.Focus.Block, _selection.Focus.Offset - 1);
            UpdateMentionSession();
        }

        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || FromCellEditor(e))
        {
            return;
        }

        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        var alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);
        e.Handled = true;

        if (_popup.IsOpen)
        {
            switch (e.Key)
            {
                case Key.Down:
                    _mentionList.SelectedIndex = (_mentionList.SelectedIndex + 1) % _candidates.Count;
                    return;
                case Key.Up:
                    _mentionList.SelectedIndex = (_mentionList.SelectedIndex - 1 + _candidates.Count) % _candidates.Count;
                    return;
                case Key.Enter or Key.Tab:
                    AcceptMention(Math.Max(0, _mentionList.SelectedIndex));
                    return;
                case Key.Escape:
                    EndMentionSession();
                    return;
            }
        }
        else if (_mentionStart is not null && e.Key == Key.Escape)
        {
            EndMentionSession();
            return;
        }

        switch (e.Key)
        {
            case Key.Left:
                MoveHorizontal(-1, ctrl, shift);
                return;
            case Key.Right:
                MoveHorizontal(1, ctrl, shift);
                return;
            case Key.Up:
                MoveTo(MoveVertical(_selection.Focus, -1), shift, keepGoal: true);
                return;
            case Key.Down:
                MoveTo(MoveVertical(_selection.Focus, 1), shift, keepGoal: true);
                return;
            case Key.PageUp or Key.PageDown:
                var pos = _selection.Focus;
                for (var i = 0; i < 15; i++)
                {
                    pos = MoveVertical(pos, e.Key == Key.PageUp ? -1 : 1);
                }

                MoveTo(pos, shift, keepGoal: true);
                return;
            case Key.Home:
                MoveTo(ctrl ? DocPosition.Start : new DocPosition(_selection.Focus.Block, LineBounds(_selection.Focus).Start), shift);
                return;
            case Key.End:
                MoveTo(ctrl ? EditorOps.EndOf(_doc) : new DocPosition(_selection.Focus.Block, LineBounds(_selection.Focus).End), shift);
                return;
        }

        if (ctrl)
        {
            switch (e.Key)
            {
                case Key.A:
                    SelectAll();
                    return;
                case Key.C:
                    _ = CopyAsync();
                    return;
            }
        }

        if (IsReadOnly)
        {
            e.Handled = false;
            return;
        }

        switch (e.Key)
        {
            case Key.Back:
                Apply(EditorOps.DeleteBackward(_doc, _selection, ctrl), ctrl ? null : "delete");
                return;
            case Key.Delete:
                Apply(EditorOps.DeleteForward(_doc, _selection, ctrl), ctrl ? null : "delete");
                return;
            case Key.Enter:
                Apply(shift ? EditorOps.InsertText(_doc, _selection, EditorOps.SoftBreak.ToString(), _pendingMarks) : EditorOps.SplitBlock(_doc, _selection), null);
                return;
            case Key.Tab when SelectionTouchesList():
                Indent(shift ? -1 : 1);
                return;
        }

        if (ctrl)
        {
            switch (e.Key)
            {
                case Key.Z when shift:
                case Key.Y:
                    Redo();
                    return;
                case Key.Z:
                    Undo();
                    return;
                case Key.X when shift:
                    ToggleMark(Mark.Strike);
                    return;
                case Key.X:
                    _ = CutAsync();
                    return;
                case Key.V:
                    _ = PasteAsync();
                    return;
                case Key.B:
                    ToggleMark(Mark.Bold);
                    return;
                case Key.I:
                    ToggleMark(Mark.Italic);
                    return;
                case Key.U:
                    ToggleMark(Mark.Underline);
                    return;
                case Key.E:
                    ToggleMark(Mark.Code);
                    return;
                case Key.H when shift:
                    ToggleMark(Mark.Highlight);
                    return;
                case Key.D0 when alt:
                    ToggleBlockType(BlockType.Paragraph);
                    return;
                case Key.D1 when alt:
                    ToggleBlockType(BlockType.Heading1);
                    return;
                case Key.D2 when alt:
                    ToggleBlockType(BlockType.Heading2);
                    return;
                case Key.D3 when alt:
                    ToggleBlockType(BlockType.Heading3);
                    return;
                case Key.D7 when shift:
                    ToggleBlockType(BlockType.NumberedItem);
                    return;
                case Key.D8 when shift:
                    ToggleBlockType(BlockType.BulletItem);
                    return;
                case Key.D9 when shift:
                    ToggleBlockType(BlockType.CheckItem);
                    return;
            }
        }

        e.Handled = false;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetPosition(this);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (FromCellEditor(e))
        {
            return;
        }

        Focus();
        e.Handled = true;
        if (HandleMediaPointer(point, e.ClickCount))
        {
            return;
        }

        // Checkbox of a check item toggles it.
        var check = _visuals.FirstOrDefault(v => v.Block.Type == BlockType.CheckItem && CheckBoxRect(v).Inflate(4).Contains(point));
        if (check is not null && !IsReadOnly)
        {
            var isChecked = check.Block.Attributes.TryGetValue("checked", out var value) && value == "true";
            var toggled = check.Block with { Attributes = check.Block.Attributes.SetItem("checked", isChecked ? "false" : "true") };
            Apply(new EditResult(_doc with { Blocks = _doc.Blocks.SetItem(check.Index, toggled) }, _selection), null);
            return;
        }

        var pos = HitTest(point);
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && LinkAt(pos) is { } url)
        {
            _ = TopLevel.GetTopLevel(this)?.Launcher.LaunchUriAsync(new Uri(url));
            return;
        }

        switch (e.ClickCount)
        {
            case 2:
                var (ws, we) = EditorOps.WordAt(_doc.Blocks[pos.Block].Text, pos.Offset);
                SetSelection(new DocSelection(new DocPosition(pos.Block, ws), new DocPosition(pos.Block, we)));
                break;
            case >= 3:
                SetSelection(new DocSelection(new DocPosition(pos.Block, 0), new DocPosition(pos.Block, _doc.Blocks[pos.Block].Length)));
                break;
            default:
                MoveTo(pos, e.KeyModifiers.HasFlag(KeyModifiers.Shift));
                _dragging = true;
                e.Pointer.Capture(this);
                break;
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_dragging)
        {
            MoveTo(HitTest(e.GetPosition(this)), extend: true);
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_dragging)
        {
            _dragging = false;
            e.Pointer.Capture(null);
        }
    }

    // ------------------------------------------------------------------ helpers

    private void MoveHorizontal(int direction, bool word, bool extend)
    {
        if (!extend && !_selection.IsCollapsed)
        {
            MoveTo(direction < 0 ? _selection.Start : _selection.End, false);
            return;
        }

        var pos = _selection.Focus;
        var text = _doc.Blocks[pos.Block].Text;
        DocPosition target;
        if (direction < 0)
        {
            target = pos.Offset > 0
                ? new DocPosition(pos.Block, word ? EditorOps.PreviousWordBoundary(text, pos.Offset) : EditorOps.PreviousCaretStop(text, pos.Offset))
                : pos.Block > 0 ? new DocPosition(pos.Block - 1, _doc.Blocks[pos.Block - 1].Length) : pos;
        }
        else
        {
            target = pos.Offset < text.Length
                ? new DocPosition(pos.Block, word ? EditorOps.NextWordBoundary(text, pos.Offset) : EditorOps.NextCaretStop(text, pos.Offset))
                : pos.Block < _doc.Blocks.Count - 1 ? new DocPosition(pos.Block + 1, 0) : pos;
        }

        MoveTo(target, extend);
    }

    private void MoveTo(DocPosition position, bool extend, bool keepGoal = false)
    {
        if (!keepGoal)
        {
            _goalX = null;
        }

        SetSelection(extend ? _selection with { Focus = position } : DocSelection.Caret(position), keepGoal);
    }

    private void SetSelection(DocSelection selection, bool keepGoal = false)
    {
        if (!keepGoal)
        {
            _goalX = null;
        }

        _selection = new DocSelection(EditorOps.Clamp(_doc, selection.Anchor), EditorOps.Clamp(_doc, selection.Focus));
        _pendingMarks = null;
        _history.Break();
        AfterSelectionChange();
    }

    private void Apply(EditResult result, string? kind)
    {
        if (ReferenceEquals(result.Document, _doc) && result.Selection == _selection)
        {
            return;
        }

        _history.Record(new EditResult(_doc, _selection), kind, DateTime.UtcNow);
        Commit(result, keepPendingMarks: kind == "type");
    }

    private void Commit(EditResult result, bool keepPendingMarks = false)
    {
        var changed = !ReferenceEquals(result.Document, _doc);
        _doc = result.Document;
        _selection = new DocSelection(EditorOps.Clamp(_doc, result.Selection.Anchor), EditorOps.Clamp(_doc, result.Selection.Focus));
        if (!keepPendingMarks)
        {
            _pendingMarks = null;
        }

        if (changed)
        {
            _syncingDocument = true;
            try
            {
                SetCurrentValue(DocumentProperty, _doc);
            }
            finally
            {
                _syncingDocument = false;
            }

            InvalidateMeasure();
            _ime.NotifyTextChanged();
        }

        AfterSelectionChange();
    }

    private void AfterSelectionChange()
    {
        UpdateMentionSession();
        _caretVisible = true;
        InvalidateVisual();
        UpdateFormatState();
        _ime.NotifyCaretMoved();
        Dispatcher.UIThread.Post(() => this.BringIntoView(CaretRect().Inflate(new Thickness(0, 24))), DispatcherPriority.Render);
    }

    private void UpdateFormatState()
    {
        bool Has(string type) => _selection.IsCollapsed
            ? (_pendingMarks ?? EditorOps.MarksAt(_doc, _selection.Focus)).Any(m => m.Type == type)
            : EditorOps.HasMarkEverywhere(_doc, _selection, type);

        FormatState = new EditorFormatState(
            _doc.Blocks[_selection.Focus.Block].Type,
            Has(Mark.Bold),
            Has(Mark.Italic),
            Has(Mark.Underline),
            Has(Mark.Strike),
            Has(Mark.Code),
            Has(Mark.Highlight),
            Has(Mark.Link),
            _history.CanUndo,
            _history.CanRedo,
            !_selection.IsCollapsed);
        FormatStateChanged?.Invoke(this, FormatState);
    }

    private bool IsWordStart()
    {
        var pos = _selection.Start;
        var text = _doc.Blocks[pos.Block].Text;
        return pos.Offset == 0 || char.IsWhiteSpace(text[pos.Offset - 1]) || text[pos.Offset - 1] is '(' or '[' or '"' or '\u201E' or '\u201C';
    }

    /// <summary>Re-reads the typed @-query, ends the session when the caret leaves it, and refreshes candidates.</summary>
    private void UpdateMentionSession()
    {
        if (_mentionStart is not { } start)
        {
            return;
        }

        var caret = _selection.Focus;
        var text = _doc.Blocks.Count > start.Block ? _doc.Blocks[start.Block].Text : string.Empty;
        if (!_selection.IsCollapsed || caret.Block != start.Block || caret.Offset <= start.Offset || start.Offset >= text.Length || text[start.Offset] != '@')
        {
            EndMentionSession();
            return;
        }

        var query = text[(start.Offset + 1)..caret.Offset];
        if (query.Length > 40 || query.Contains('\n', StringComparison.Ordinal) || query.EndsWith("  ", StringComparison.Ordinal) || query.Contains('\uFFFC', StringComparison.Ordinal))
        {
            EndMentionSession();
            return;
        }

        _ = LookupMentionsAsync(query);
    }

    private async Task LookupMentionsAsync(string query)
    {
        if (MentionProvider is not { } provider)
        {
            return;
        }

        _mentionLookup?.Cancel();
        _mentionLookup?.Dispose();
        var cts = _mentionLookup = new CancellationTokenSource();
        IReadOnlyList<MentionCandidate> found;
        try
        {
            found = await provider(query, cts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (cts.IsCancellationRequested || _mentionStart is null)
        {
            return;
        }

        _candidates = [.. found];
        _mentionList.ItemsSource = _candidates;
        if (_candidates.Count == 0)
        {
            _popup.IsOpen = false;
            return;
        }

        _mentionList.SelectedIndex = 0;
        if (_popup.Child is Border border)
        {
            border.Background = PopupBackground;
            border.BorderBrush = AccentBrush;
        }

        var caret = CaretRect();
        _popup.PlacementRect = new Rect(caret.X, caret.Y, 2, caret.Height);
        _popup.IsOpen = true;
    }

    private void EndMentionSession()
    {
        _mentionStart = null;
        _mentionLookup?.Cancel();
        _candidates = [];
        _popup.IsOpen = false;
    }

    private bool SelectionTouchesList()
    {
        for (var i = _selection.Start.Block; i <= _selection.End.Block; i++)
        {
            if (BlockType.IsListItem(_doc.Blocks[i].Type))
            {
                return true;
            }
        }

        return false;
    }

    private string? LinkAt(DocPosition pos)
    {
        var block = _doc.Blocks[pos.Block];
        var (_, right) = EditorOps.Split(block.Inlines, pos.Offset);
        var url = (right.FirstOrDefault() as TextRun)?.Marks.FirstOrDefault(m => m.Type == Mark.Link)?.Value;
        return url is not null && IsSafeLink(url) ? url : null;
    }

    private static bool IsSafeLink(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" or "mailto";

    private async Task CopyAsync()
    {
        if (!_selection.IsCollapsed && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(EditorOps.GetText(_doc, _selection));
        }
    }

    private async Task CutAsync()
    {
        if (_selection.IsCollapsed)
        {
            return;
        }

        await CopyAsync();
        Apply(EditorOps.DeleteSelection(_doc, _selection), null);
    }

    private async Task PasteAsync()
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard)
        {
            return;
        }

        var text = await clipboard.TryGetTextAsync();
        if (!string.IsNullOrEmpty(text))
        {
            Apply(EditorOps.InsertText(_doc, _selection, text.Replace("\t", "    ", StringComparison.Ordinal), _pendingMarks), null);
        }
    }

    /// <summary>Typography and spacing of one block type.</summary>
    private sealed record BlockStyle(
        Typeface Typeface,
        double FontSize,
        double LineHeight,
        double SpaceBefore,
        double SpaceAfter,
        double Left,
        double Right,
        double PadTop,
        double PadBottom,
        IBrush? Foreground);

    /// <summary>Laid-out block: text origin and the full vertical band it occupies.</summary>
    private sealed record BlockVisual(int Index, Block Block, TextLayout? Layout, Point Origin, Rect Bounds, string? Marker, BlockStyle Style);
}
