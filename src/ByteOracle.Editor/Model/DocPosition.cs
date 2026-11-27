namespace ByteOracle.Editor.Model;

/// <summary>
/// A caret position: block index plus offset into the block's text. In offset space every
/// <see cref="TextRun"/> character counts as one unit and every atomic inline (mention, unknown
/// node) counts as exactly one unit (rendered as U+FFFC in the text projection).
/// </summary>
public readonly record struct DocPosition(int Block, int Offset) : IComparable<DocPosition>
{
    public static DocPosition Start { get; } = new(0, 0);

    public int CompareTo(DocPosition other) =>
        Block != other.Block ? Block.CompareTo(other.Block) : Offset.CompareTo(other.Offset);

    public static bool operator <(DocPosition a, DocPosition b) => a.CompareTo(b) < 0;

    public static bool operator >(DocPosition a, DocPosition b) => a.CompareTo(b) > 0;

    public static bool operator <=(DocPosition a, DocPosition b) => a.CompareTo(b) <= 0;

    public static bool operator >=(DocPosition a, DocPosition b) => a.CompareTo(b) >= 0;
}

/// <summary>An anchor (where the selection started) and a focus (where the caret is).</summary>
public readonly record struct DocSelection(DocPosition Anchor, DocPosition Focus)
{
    public DocPosition Start => Anchor <= Focus ? Anchor : Focus;

    public DocPosition End => Anchor <= Focus ? Focus : Anchor;

    public bool IsCollapsed => Anchor == Focus;

    public static DocSelection Caret(DocPosition position) => new(position, position);

    public static DocSelection Caret(int block, int offset) => Caret(new DocPosition(block, offset));
}

/// <summary>Result of an editing operation.</summary>
public readonly record struct EditResult(EditorDocument Document, DocSelection Selection);
