using ByteOracle.Domain.Objects;

namespace ByteOracle.Desktop.Services;

/// <summary>Opens a record by id from anywhere (dashboard, search, command palette).</summary>
public sealed class RecordNavigator
{
    private Func<ObjectKind, Guid, Task>? _handler;
    private Func<Guid, Task>? _networkHandler;
    private Func<Guid, Task>? _timelineHandler;

    public void Attach(Func<ObjectKind, Guid, Task> handler, Func<Guid, Task>? networkHandler = null, Func<Guid, Task>? timelineHandler = null)
    {
        _handler = handler;
        _networkHandler = networkHandler;
        _timelineHandler = timelineHandler;
    }

    public void Detach()
    {
        _handler = null;
        _networkHandler = null;
        _timelineHandler = null;
    }

    /// <summary>Opens the timeline filtered to one record.</summary>
    public Task ShowInTimelineAsync(Guid id) => _timelineHandler?.Invoke(id) ?? Task.CompletedTask;

    public Task OpenAsync(ObjectKind kind, Guid id) => _handler?.Invoke(kind, id) ?? Task.CompletedTask;

    /// <summary>Opens the network page centred on a record.</summary>
    public Task ShowInNetworkAsync(Guid id) => _networkHandler?.Invoke(id) ?? Task.CompletedTask;
}
