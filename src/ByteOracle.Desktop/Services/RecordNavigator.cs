using ByteOracle.Domain.Objects;

namespace ByteOracle.Desktop.Services;

/// <summary>Opens a record by id from anywhere (dashboard, search, command palette).</summary>
public sealed class RecordNavigator
{
    private Func<ObjectKind, Guid, Task>? _handler;
    private Func<Guid, Task>? _networkHandler;

    public void Attach(Func<ObjectKind, Guid, Task> handler, Func<Guid, Task>? networkHandler = null)
    {
        _handler = handler;
        _networkHandler = networkHandler;
    }

    public void Detach()
    {
        _handler = null;
        _networkHandler = null;
    }

    public Task OpenAsync(ObjectKind kind, Guid id) => _handler?.Invoke(kind, id) ?? Task.CompletedTask;

    /// <summary>Opens the network page centred on a record.</summary>
    public Task ShowInNetworkAsync(Guid id) => _networkHandler?.Invoke(id) ?? Task.CompletedTask;
}
