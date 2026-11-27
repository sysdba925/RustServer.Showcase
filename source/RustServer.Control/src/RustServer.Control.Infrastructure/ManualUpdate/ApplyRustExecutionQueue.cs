using System.Threading.Channels;
using RustServer.Control.Application.ManualUpdate;
using RustServer.Control.Domain.ManualUpdate;

namespace RustServer.Control.Infrastructure.ManualUpdate;

/// <summary>Dispatches persisted ApplyRust IDs; incomplete work is never replayed on restart.</summary>
public sealed class ApplyRustExecutionQueue : IManualUpdateExecutionPort
{
    private readonly Channel<Guid> _queue = Channel.CreateUnbounded<Guid>(
        new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false
        });

    public ManualUpdateOperationType Type => ManualUpdateOperationType.ApplyRust;

    public bool TryDispatch(Guid operationId) =>
        operationId != Guid.Empty && _queue.Writer.TryWrite(operationId);

    public ValueTask<Guid> DequeueAsync(CancellationToken cancellationToken) =>
        _queue.Reader.ReadAsync(cancellationToken);
}
