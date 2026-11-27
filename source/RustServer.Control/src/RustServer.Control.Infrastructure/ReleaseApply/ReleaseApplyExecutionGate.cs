namespace RustServer.Control.Infrastructure.ReleaseApply;

/// <summary>
/// Coordinates scheduling, running tasks and Reset Release. A reset can invalidate
/// pending or interrupted operations but never race with an actively executing task.
/// </summary>
public sealed class ReleaseApplyExecutionGate : IDisposable
{
    private readonly SemaphoreSlim _semaphore = new(1, 1);

    public bool TryEnter()
    {
        return _semaphore.Wait(0);
    }

    public Task EnterAsync(CancellationToken cancellationToken = default)
    {
        return _semaphore.WaitAsync(cancellationToken);
    }

    public void Exit()
    {
        _semaphore.Release();
    }

    public void Dispose()
    {
        _semaphore.Dispose();
    }
}
