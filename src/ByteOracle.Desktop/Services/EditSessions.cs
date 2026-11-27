namespace ByteOracle.Desktop.Services;

/// <summary>
/// Pages with autosave register a flush callback here. Before the vault locks (manually, by
/// auto-lock or on exit) all pending edits are written, so a debounce window never loses work.
/// </summary>
public sealed class EditSessions
{
    private readonly List<Func<Task>> _flushers = [];

    public void Register(Func<Task> flush) => _flushers.Add(flush);

    public void Unregister(Func<Task> flush) => _flushers.Remove(flush);

    public async Task FlushAllAsync()
    {
        foreach (var flush in _flushers.ToArray())
        {
            await flush();
        }
    }
}
