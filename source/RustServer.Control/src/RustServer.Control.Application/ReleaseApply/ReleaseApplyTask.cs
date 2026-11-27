using RustServer.Control.Domain.Operations;

namespace RustServer.Control.Application.ReleaseApply;

/// <summary>
/// A durable execution request. One attempt has one automatic operation or several
/// sequential advanced operations; the Release Apply Session owns the workflow stage.
/// </summary>
public enum ReleaseApplyMode
{
    Normal,
    Advanced
}

public sealed record ReleaseApplyTask(
    Guid OperationId,
    Guid AttemptId,
    string ReleaseId,
    ReleaseApplyMode Mode,
    bool SelectFirst,
    bool ReplaceExisting,
    OperationStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? FinishedAt,
    string? Error);

public interface IReleaseApplyTaskStore
{
    ReleaseApplyTask? Get(Guid operationId);
    IReadOnlyList<ReleaseApplyTask> All();
    bool HasActive();
    void Create(ReleaseApplyTask task);
    void Update(ReleaseApplyTask task);
}

public interface IReleaseApplyTaskQueue
{
    bool TryEnqueue(Guid operationId);
    ValueTask<Guid> DequeueAsync(CancellationToken cancellationToken = default);
}
