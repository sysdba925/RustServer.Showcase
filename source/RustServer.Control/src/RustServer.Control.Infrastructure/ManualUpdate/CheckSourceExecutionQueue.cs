using System.Threading.Channels;
using RustServer.Control.Application.ManualUpdate;
using RustServer.Control.Domain.ManualUpdate;

namespace RustServer.Control.Infrastructure.ManualUpdate;

/// <summary>
/// Dispatches already persisted IDs only. The durable Manual Update workflow
/// remains the sole operation store; the channel is never replayed on restart.
/// </summary>
public sealed class CheckSourceExecutionQueue : IManualUpdateExecutionPort
{
    private readonly Channel<Guid> _queue = Channel.CreateUnbounded<Guid>(
        new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false,
            AllowSynchronousContinuations = false
        });

    public ManualUpdateOperationType Type => ManualUpdateOperationType.CheckSource;

    public bool TryDispatch(Guid operationId) =>
        operationId != Guid.Empty && _queue.Writer.TryWrite(operationId);

    public ValueTask<Guid> DequeueAsync(CancellationToken cancellationToken) =>
        _queue.Reader.ReadAsync(cancellationToken);
}
