using System.Threading.Channels;
using RustServer.Control.Application.ManualUpdate;
using RustServer.Control.Domain.ManualUpdate;

namespace RustServer.Control.Infrastructure.ManualUpdate;

/// <summary>Dispatches only explicitly queued publication operation IDs; never replays on restart.</summary>
public sealed class PublishReleaseExecutionQueue : IManualUpdateExecutionPort
{
    private readonly Channel<Guid> _queue = Channel.CreateUnbounded<Guid>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });

    public ManualUpdateOperationType Type => ManualUpdateOperationType.PublishRelease;
    public bool TryDispatch(Guid operationId) =>
        operationId != Guid.Empty && _queue.Writer.TryWrite(operationId);
    public ValueTask<Guid> DequeueAsync(CancellationToken cancellationToken) =>
        _queue.Reader.ReadAsync(cancellationToken);
}
