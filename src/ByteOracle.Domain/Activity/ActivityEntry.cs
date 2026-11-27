using ByteOracle.Domain.Common;

namespace ByteOracle.Domain.Activity;

public enum ActivityAction
{
    VaultCreated = 1,
    VaultUnlocked = 2,
    VaultLocked = 3,
    PasswordChanged = 4,
    Created = 10,
    Updated = 11,
    Archived = 12,
    Restored = 13,
    Deleted = 14,
    Linked = 20,
    Unlinked = 21,
    FileAttached = 30,
    BackupCreated = 40,
}

/// <summary>Append-only history entry. Powers record history and the dashboard activity feed.</summary>
public sealed class ActivityEntry
{
    public ActivityEntry(ActivityAction action, Guid? objectId = null, string? objectTitle = null, string? detailsJson = null)
    {
        Action = action;
        ObjectId = objectId;
        ObjectTitle = objectTitle;
        DetailsJson = detailsJson;
    }

    public long Id { get; private set; }

    public DateTime OccurredAtUtc { get; private set; } = DateTime.UtcNow;

    public ActivityAction Action { get; private set; }

    /// <summary>Not a foreign key: history must survive deletion of the record.</summary>
    public Guid? ObjectId { get; private set; }

    /// <summary>Title snapshot at the time of the action.</summary>
    public string? ObjectTitle { get; private set; }

    public string? DetailsJson { get; private set; }
}
