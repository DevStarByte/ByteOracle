using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using Avalonia.Media;
using Avalonia.Threading;
using ByteOracle.Editor.Model;
using ByteOracle.Editor.View;
using TextRun = ByteOracle.Editor.Model.TextRun;

namespace ByteOracle.Desktop.Tests;

/// <summary>
/// Input prototype checks for the native editor: real key/text events through the headless
/// platform, Markdown shortcuts, formatting, undo, and the IME client contract (preedit + commit).
/// </summary>
public sealed class EditorViewTests
{
    private static (Window Window, EditorView Editor) Create(EditorDocument? doc = null)
    {
        var editor = new EditorView
        {
            Document = doc ?? EditorDocument.Empty,
            BodyFont = (FontFamily)Avalonia.Application.Current!.FindResource("UiFont")!,
            HeadingFont = (FontFamily)Avalonia.Application.Current!.FindResource("DisplayFont")!,
            MonoFont = (FontFamily)Avalonia.Application.Current!.FindResource("MonoFont")!,
            TextBrush = new SolidColorBrush(Color.Parse("#E6EEF5")),
            MutedBrush = new SolidColorBrush(Color.Parse("#8A9AAB")),
            AccentBrush = new SolidColorBrush(Color.Parse("#00E5FF")),
            Placeholder = "Start writing…",
            Margin = new Thickness(32, 24),
        };
        var window = new Window
        {
            Width = 760,
            Height = 560,
            Background = new SolidColorBrush(Color.Parse("#101720")),
            Content = new ScrollViewer { Content = editor, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled },
        };
        window.Show();
        editor.Focus();
        Pump();
        return (window, editor);
    }

    private static void Pump()
    {
        for (var i = 0; i < 4; i++)
        {
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static void Type(Window window, string text)
    {
        foreach (var element in System.Globalization.StringInfo.GetTextElementEnumerator(text).AsEnumerable())
        {
            window.KeyTextInput(element);
        }

        Pump();
    }

    private static void Press(Window window, Key key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPress(key, modifiers, PhysicalKey.None, null);
        window.KeyRelease(key, modifiers, PhysicalKey.None, null);
        Pump();
    }

    private static string Texts(EditorDocument d) => string.Join("|", d.Blocks.Select(b => $"{b.Type}:{b.Text}"));

    [AvaloniaFact]
    public void German_text_umlauts_and_emoji_are_typed_verbatim()
    {
        var (window, editor) = Create();
        Type(window, "Grüße aus Köln, Straße 7 👍");
        Assert.Equal("paragraph:Grüße aus Köln, Straße 7 👍", Texts(editor.Document));

        Press(window, Key.Back);
        Assert.Equal("paragraph:Grüße aus Köln, Straße 7 ", Texts(editor.Document)); // emoji removed as one unit
        window.Close();
    }

    [AvaloniaFact]
    public void Markdown_shortcuts_lists_and_enter_behave_like_a_document_editor()
    {
        var (window, editor) = Create();
        Type(window, "# Subject profile");
        Press(window, Key.Enter);
        Type(window, "- first");
        Press(window, Key.Enter);
        Type(window, "second");
        Press(window, Key.Tab);
        Press(window, Key.Enter);
        Press(window, Key.Enter); // empty nested item: outdent
        Press(window, Key.Enter); // empty item: leave list
        Type(window, "Plain text");

        Assert.Equal("heading1:Subject profile|bullet:first|bullet:second|paragraph:Plain text", Texts(editor.Document));
        Assert.Equal(1, editor.Document.Blocks[2].Indent);
        window.Close();
    }

    [AvaloniaFact]
    public void Ctrl_b_applies_to_following_text_and_undo_reverts()
    {
        var (window, editor) = Create();
        Type(window, "plain ");
        Press(window, Key.B, RawInputModifiers.Control);
        Assert.True(editor.FormatState.Bold);
        Type(window, "bold");

        var runs = editor.Document.Blocks[0].Inlines.Cast<TextRun>().ToList();
        Assert.Equal(["plain ", "bold"], runs.Select(r => r.Text));
        Assert.True(runs[1].HasMark(Mark.Bold));

        Press(window, Key.Z, RawInputModifiers.Control);
        Assert.Equal("paragraph:plain ", Texts(editor.Document));
        Press(window, Key.Y, RawInputModifiers.Control);
        Assert.Equal("paragraph:plain bold", Texts(editor.Document));
        window.Close();
    }

    [AvaloniaFact]
    public void Ime_preedit_is_shown_but_not_committed_until_text_input()
    {
        var (window, editor) = Create();
        Type(window, "Code name: ");

        var request = new TextInputMethodClientRequestedEventArgs { RoutedEvent = InputElement.TextInputMethodClientRequestedEvent };
        editor.RaiseEvent(request);
        var client = Assert.IsAssignableFrom<TextInputMethodClient>(request.Client);
        Assert.True(client.SupportsPreedit);
        Assert.Equal("Code name: ", client.SurroundingText);
        Assert.Equal(new TextSelection(11, 11), client.Selection);

        var caretBefore = client.CursorRectangle;
        client.SetPreeditText("にほん", 3);
        Pump();
        Assert.Equal("paragraph:Code name: ", Texts(editor.Document)); // composition is not document content
        Assert.True(client.CursorRectangle.X > caretBefore.X); // caret follows the preedit for the candidate window

        client.SetPreeditText(null);
        window.KeyTextInput("日本");
        Pump();
        Assert.Equal("paragraph:Code name: 日本", Texts(editor.Document));
        Assert.Equal(new TextSelection(13, 13), client.Selection);
        window.Close();
    }

    [AvaloniaFact]
    public void Clicking_places_the_caret_and_shift_click_selects()
    {
        var (window, editor) = Create(new EditorDocument([Block.Paragraph("Surveillance report for Pier 41")]));
        window.MouseDown(new Point(34, 34), MouseButton.Left);
        window.MouseUp(new Point(34, 34), MouseButton.Left);
        Pump();
        Assert.Equal(0, editor.Selection.Focus.Offset);

        window.MouseDown(new Point(700, 34), MouseButton.Left, RawInputModifiers.Shift);
        window.MouseUp(new Point(700, 34), MouseButton.Left, RawInputModifiers.Shift);
        Pump();
        Assert.Equal(31, editor.Selection.End.Offset);
        Assert.True(editor.FormatState.HasSelection);
        window.Close();
    }

    [AvaloniaFact]
    public void Renders_formatted_document()
    {
        var doc = new EditorDocument(
        [
            Block.Create(BlockType.Heading1, new TextRun("Operation Nightfall", [])),
            Block.Create(
                BlockType.Paragraph,
                new TextRun("Subject was observed at ", []),
                new TextRun("Pier 41", [new Mark(Mark.Bold)]),
                new TextRun(" on 14 Nov. Contact used the alias ", []),
                new TextRun("blue_lantern", [new Mark(Mark.Code)]),
                new TextRun(". See ", []),
                new TextRun("harbour registry", [Mark.LinkTo("https://example.org")]),
                new TextRun(" for vessel records; ", []),
                new TextRun("unverified", [new Mark(Mark.Highlight)]),
                new TextRun(".", [])),
            Block.Create(BlockType.Heading2, new TextRun("Open questions", [])),
            Block.Create(BlockType.CheckItem, new TextRun("Confirm alibi with second source", [])) with { Attributes = System.Collections.Immutable.ImmutableDictionary<string, string>.Empty.Add("checked", "true") },
            Block.Create(BlockType.CheckItem, new TextRun("Identify the courier", [])),
            Block.Create(BlockType.NumberedItem, new TextRun("Warehouse lease", [])),
            Block.Create(BlockType.NumberedItem, new TextRun("Shell company director", [])) with { Indent = 1 },
            Block.Create(BlockType.NumberedItem, new TextRun("Payment trail", [])),
            Block.Create(BlockType.BulletItem, new TextRun("Grüße, Straße, Æsir, 東京 — mixed scripts render", [new Mark(Mark.Italic)])),
            Block.Create(BlockType.Quote, new TextRun("\"Nothing moves at the pier without Hale knowing.\"", [])),
        ]);
        var (window, editor) = Create(doc);
        editor.SelectAll();
        Press(window, Key.Right); // collapse to end
        Pump();

        var dir = Environment.GetEnvironmentVariable("BYTEORACLE_SCREENSHOTS") is { Length: > 0 } d ? d : Path.Combine(TestEnvironment.Home, "screenshots");
        Directory.CreateDirectory(dir);
        using var frame = window.CaptureRenderedFrame();
        frame?.Save(Path.Combine(dir, "editor.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        Assert.Equal(EditorOps.EndOf(doc), editor.Selection.Focus);
        window.Close();
    }
}

public sealed class EditorMentionTests
{
    private static readonly MentionCandidate Hale = new(Guid.NewGuid(), "Viktor Hale", "ENT-2026-0001", Color.Parse("#3987E5"));
    private static readonly MentionCandidate Helix = new(Guid.NewGuid(), "Helix Logistics", "ENT-2026-0006", Color.Parse("#199E70"));

    private static (Window Window, EditorView Editor) Create()
    {
        var editor = new EditorView
        {
            BodyFont = (FontFamily)Avalonia.Application.Current!.FindResource("UiFont")!,
            HeadingFont = (FontFamily)Avalonia.Application.Current!.FindResource("DisplayFont")!,
            MonoFont = (FontFamily)Avalonia.Application.Current!.FindResource("MonoFont")!,
            TextBrush = new SolidColorBrush(Color.Parse("#E6EEF5")),
            MutedBrush = new SolidColorBrush(Color.Parse("#8A9AAB")),
            AccentBrush = new SolidColorBrush(Color.Parse("#00E5FF")),
            MentionProvider = (query, _) => Task.FromResult<IReadOnlyList<MentionCandidate>>(
                new[] { Hale, Helix }.Where(c => c.Label.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList()),
            Margin = new Thickness(32, 24),
        };
        var window = new Window { Width = 760, Height = 420, Background = new SolidColorBrush(Color.Parse("#101720")), Content = editor };
        window.Show();
        editor.Focus();
        Pump();
        return (window, editor);
    }

    private static void Pump()
    {
        for (var i = 0; i < 6; i++)
        {
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static void Type(Window window, string text)
    {
        foreach (var ch in text)
        {
            window.KeyTextInput(ch.ToString());
            Pump();
        }
    }

    [AvaloniaFact]
    public void Typing_at_opens_the_list_narrows_it_and_enter_inserts_a_mention()
    {
        var (window, editor) = Create();
        Type(window, "Met @h");
        Assert.True(editor.IsMentionPopupOpen);
        Assert.Equal(2, editor.MentionCandidates.Count);

        Type(window, "el");
        Assert.Equal(["Helix Logistics"], editor.MentionCandidates.Select(c => c.Label));
        Type(window, "\b".Length == 2 ? string.Empty : string.Empty);
        window.KeyPress(Key.Back, RawInputModifiers.None, PhysicalKey.None, null);
        window.KeyPress(Key.Back, RawInputModifiers.None, PhysicalKey.None, null);
        Pump();
        Assert.Equal(2, editor.MentionCandidates.Count); // query back to "h"

        window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.None, null);
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.None, null);
        Pump();
        Assert.False(editor.IsMentionPopupOpen);
        var mention = Assert.IsType<Mention>(editor.Document.Blocks[0].Inlines[1]);
        Assert.Equal(Helix.Id, mention.ObjectId);
        Assert.Equal([Helix.Id], EditorDocumentSerializer.GetMentions(editor.Document));

        Type(window, "today.");
        Assert.Equal("Met Helix Logistics today.", editor.Document.Blocks[0].PlainText);
        window.Close();
    }

    [AvaloniaFact]
    public void At_inside_a_word_does_not_start_a_mention_and_escape_cancels()
    {
        var (window, editor) = Create();
        Type(window, "mail@");
        Assert.False(editor.IsMentionPopupOpen);

        Type(window, " @vik");
        Assert.True(editor.IsMentionPopupOpen);
        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null);
        Pump();
        Assert.False(editor.IsMentionPopupOpen);
        Assert.Equal("mail@ @vik", editor.Document.Blocks[0].PlainText); // text stays as typed
        window.Close();
    }

    [AvaloniaFact]
    public void Mentions_render_as_chips_and_count_as_one_caret_step()
    {
        var doc = new EditorDocument([Block.Create(BlockType.Paragraph,
            new TextRun("Lindqvist reports to ", []), new Mention(Hale.Id, Hale.Label), new TextRun(" and signs for ", []), new Mention(Helix.Id, Helix.Label), new TextRun(".", []))]);
        var (window, editor) = Create();
        editor.Document = doc;
        Pump();
        editor.SelectAll();
        window.KeyPress(Key.Left, RawInputModifiers.None, PhysicalKey.None, null); // caret to start
        for (var i = 0; i < 22; i++)
        {
            window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.None, null);
        }

        Pump();
        Assert.Equal(22, editor.Selection.Focus.Offset); // 21 characters + 1 for the chip

        var dir = Environment.GetEnvironmentVariable("BYTEORACLE_SCREENSHOTS") is { Length: > 0 } d ? d : Path.Combine(TestEnvironment.Home, "screenshots");
        Directory.CreateDirectory(dir);
        Type(window, " ");
        Type(window, "@vi");
        using var frame = window.CaptureRenderedFrame();
        frame?.Save(Path.Combine(dir, "editor-mentions.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        window.Close();
    }
}

internal static class TextElementEnumeratorExtensions
{
    public static IEnumerable<string> AsEnumerable(this System.Globalization.TextElementEnumerator e)
    {
        while (e.MoveNext())
        {
            yield return e.GetTextElement();
        }
    }
}
