using RustServer.Control.Domain.ManualUpdate;
using RustServer.Control.Domain.ReleaseApply;

namespace RustServer.Control.Application.ManualUpdate;

/// <summary>
/// One durable authority for the current workflow and historical operation snapshots.
/// ChangeAsync serializes load/transition/save as one atomic critical section.
/// </summary>
public interface IManualUpdateWorkflowStore
{
    Task<ManualUpdateWorkflowSnapshot> LoadAsync(CancellationToken cancellationToken = default);

    Task<ManualUpdateWorkflowSnapshot> ChangeAsync(
        Func<ManualUpdateWorkflowSnapshot, ManualUpdateWorkflowSnapshot> change,
        CancellationToken cancellationToken = default);

    Task<ManualUpdateOperationSnapshot?> FindOperationAsync(
        Guid operationId, CancellationToken cancellationToken = default);

    Task<ManualUpdateWorkflowSnapshot> DiscardAsync(CancellationToken cancellationToken = default);

    Task<ManualUpdateWorkflowSnapshot> CompletePublishedAsync(
        Guid operationId, ReleasePackage release, CancellationToken cancellationToken = default);
}
