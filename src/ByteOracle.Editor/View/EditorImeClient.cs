using Avalonia;
using Avalonia.Input.TextInput;

namespace ByteOracle.Editor.View;

/// <summary>
/// Bridges the editor to the platform input method (IBus/fcitx on Linux, TSF/IMM on Windows,
/// NSTextInputClient on macOS). The IME sees the block containing the caret as its surrounding
/// text, shows its candidate window at the caret, and streams uncommitted (preedit) text that the
/// editor renders underlined in place. Committed text arrives through the normal TextInput event.
/// </summary>
internal sealed class EditorImeClient(EditorView view) : TextInputMethodClient
{
    public override Visual TextViewVisual => view;

    public override bool SupportsPreedit => true;

    public override bool SupportsSurroundingText => true;

    public override string SurroundingText => view.FocusBlockText;

    public override Rect CursorRectangle => view.CaretRectangle;

    public override TextSelection Selection
    {
        get
        {
            var (start, end) = view.SelectionInFocusBlock;
            return new TextSelection(start, end);
        }

        set => view.SelectInFocusBlock(value.Start, value.End);
    }

    public override void SetPreeditText(string? preeditText) => view.SetPreedit(preeditText, null);

    public override void SetPreeditText(string? preeditText, int? cursorPos) => view.SetPreedit(preeditText, cursorPos);

    internal void NotifyCaretMoved()
    {
        RaiseCursorRectangleChanged();
        RaiseSelectionChanged();
    }

    internal void NotifyTextChanged() => RaiseSurroundingTextChanged();
}
