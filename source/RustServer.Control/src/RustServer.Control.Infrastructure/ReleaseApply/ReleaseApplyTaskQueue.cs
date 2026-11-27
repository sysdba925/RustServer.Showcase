using System.Threading.Channels;
using RustServer.Control.Application.ReleaseApply;

namespace RustServer.Control.Infrastructure.ReleaseApply;

public sealed class ReleaseApplyTaskQueue : IReleaseApplyTaskQueue
{
    private readonly Channel<Guid> _channel = Channel.CreateUnbounded<Guid>(
        new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false
        });

    public bool TryEnqueue(Guid operationId)
    {
        return _channel.Writer.TryWrite(operationId);
    }

    public ValueTask<Guid> DequeueAsync(CancellationToken cancellationToken = default)
    {
        return _channel.Reader.ReadAsync(cancellationToken);
    }
}
