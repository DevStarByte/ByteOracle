using ByteOracle.Domain.Objects;

namespace ByteOracle.Desktop.Services;

/// <summary>Opens a record by id from anywhere (dashboard, search, command palette).</summary>
public sealed class RecordNavigator
{
    private Func<ObjectKind, Guid, Task>? _handler;

    public void Attach(Func<ObjectKind, Guid, Task> handler) => _handler = handler;

    public void Detach() => _handler = null;

    public Task OpenAsync(ObjectKind kind, Guid id) => _handler?.Invoke(kind, id) ?? Task.CompletedTask;
}
