namespace ByteOracle.Editor.Model;

/// <summary>
/// Snapshot-based undo/redo. Documents are immutable, so a history entry is just the previous
/// document and selection. Consecutive edits of the same kind within <see cref="CoalesceWindow"/>
/// (e.g. typing a word) collapse into one undo step.
/// </summary>
public sealed class UndoHistory
{
    public static readonly TimeSpan CoalesceWindow = TimeSpan.FromSeconds(1.2);

    private const int Capacity = 500;

    private readonly LinkedList<EditResult> _undo = new();
    private readonly Stack<EditResult> _redo = new();
    private string? _lastKind;
    private DateTime _lastEditUtc;

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

    /// <summary>Records the state before an edit.</summary>
    /// <param name="before">Document and selection before the edit.</param>
    /// <param name="kind">Edit category; equal consecutive kinds may coalesce. <c>null</c> never coalesces.</param>
    /// <param name="nowUtc">Current time (injectable for tests).</param>
    public void Record(EditResult before, string? kind, DateTime nowUtc)
    {
        var coalesce = kind is not null && kind == _lastKind && nowUtc - _lastEditUtc < CoalesceWindow && _undo.Count > 0;
        if (!coalesce)
        {
            _undo.AddLast(before);
            if (_undo.Count > Capacity)
            {
                _undo.RemoveFirst();
            }
        }

        _lastKind = kind;
        _lastEditUtc = nowUtc;
        _redo.Clear();
    }

    /// <summary>Ends coalescing, e.g. after the caret moved.</summary>
    public void Break() => _lastKind = null;

    public EditResult? Undo(EditResult current)
    {
        if (_undo.Last is not { } node)
        {
            return null;
        }

        _undo.RemoveLast();
        _redo.Push(current);
        _lastKind = null;
        return node.Value;
    }

    public EditResult? Redo(EditResult current)
    {
        if (_redo.Count == 0)
        {
            return null;
        }

        _undo.AddLast(current);
        _lastKind = null;
        return _redo.Pop();
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
        _lastKind = null;
    }
}
