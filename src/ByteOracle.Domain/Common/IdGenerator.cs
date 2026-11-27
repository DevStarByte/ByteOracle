namespace ByteOracle.Domain.Common;

/// <summary>
/// Creates identifiers for all persisted records. Version 7 GUIDs are time-ordered,
/// which keeps SQLite B-tree inserts sequential and IDs roughly sortable by creation time.
/// </summary>
public static class IdGenerator
{
    public static Guid NewId() => Guid.CreateVersion7();
}
