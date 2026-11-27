namespace ByteOracle.Editor.View;

/// <summary>Formatting at the caret or across the selection, for toolbar button states.</summary>
public sealed record EditorFormatState(
    string BlockType,
    bool Bold,
    bool Italic,
    bool Underline,
    bool Strike,
    bool Code,
    bool Highlight,
    bool Link,
    bool CanUndo,
    bool CanRedo,
    bool HasSelection)
{
    public static EditorFormatState Default { get; } = new(Model.BlockType.Paragraph, false, false, false, false, false, false, false, false, false, false);
}
