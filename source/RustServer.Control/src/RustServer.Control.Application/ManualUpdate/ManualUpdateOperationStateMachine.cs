using RustServer.Control.Domain.ManualUpdate;

namespace RustServer.Control.Application.ManualUpdate;

/// <summary>
/// Deterministic lifecycle and ordered, operation-specific steps. Does not run commands.
/// </summary>
public sealed class ManualUpdateOperationStateMachine
{
    public ManualUpdateOperationSnapshot Queue(
        Guid workflowId,
        Guid operationId,
        ManualUpdateOperationType type,
        ManualUpdatePreparationMode? preparationMode = null,
        string? oxideVersionId = null)
    {
        if (workflowId == Guid.Empty || operationId == Guid.Empty)
        {
            throw new ManualUpdateTransitionException("Workflow and operation identities must be nonempty.");
        }

        if (!Enum.IsDefined(type))
        {
            throw new ManualUpdateTransitionException("Unknown Manual Update operation type.");
        }

        if (type == ManualUpdateOperationType.PrepareRust)
        {
            if (preparationMode is null || !Enum.IsDefined(preparationMode.Value))
            {
                throw new ManualUpdateTransitionException("PrepareRust requires a valid preparation mode.");
            }
        }
        else if (preparationMode is not null)
        {
            throw new ManualUpdateTransitionException("Only PrepareRust accepts a preparation mode.");
        }

        if (type == ManualUpdateOperationType.ApplyOxide)
        {
            if (string.IsNullOrWhiteSpace(oxideVersionId))
            {
                throw new ManualUpdateTransitionException("ApplyOxide requires the selected Oxide version.");
            }
        }
        else if (oxideVersionId is not null)
        {
            throw new ManualUpdateTransitionException("Only ApplyOxide accepts an Oxide version.");
        }

        return new ManualUpdateOperationSnapshot(
            operationId, workflowId, type, ManualUpdateOperationStatus.Queued,
            preparationMode, oxideVersionId, null, $"Queued {type}.",
            null, [], null, null, false);
    }

    public ManualUpdateOperationSnapshot Start(ManualUpdateOperationSnapshot operation)
    {
        if (operation.Status != ManualUpdateOperationStatus.Queued)
        {
            throw new ManualUpdateTransitionException("Only a queued Manual Update operation may start.");
        }

        return operation with
        {
            Status = ManualUpdateOperationStatus.Running,
            Description = $"Running {operation.Type}."
        };
    }

    public ManualUpdateOperationSnapshot Advance(
        ManualUpdateOperationSnapshot operation, CheckSourceStep step, string description, int? progress = null) =>
        AdvanceCore(operation, ManualUpdateOperationType.CheckSource, step, description, progress);

    public ManualUpdateOperationSnapshot Advance(
        ManualUpdateOperationSnapshot operation, PrepareRustStep step, string description, int? progress = null) =>
        AdvanceCore(operation, ManualUpdateOperationType.PrepareRust, step, description, progress);

    public ManualUpdateOperationSnapshot Advance(
        ManualUpdateOperationSnapshot operation, ApplyRustStep step, string description, int? progress = null) =>
        AdvanceCore(operation, ManualUpdateOperationType.ApplyRust, step, description, progress);

    public ManualUpdateOperationSnapshot Advance(
        ManualUpdateOperationSnapshot operation, ApplyOxideStep step, string description, int? progress = null) =>
        AdvanceCore(operation, ManualUpdateOperationType.ApplyOxide, step, description, progress);

    public ManualUpdateOperationSnapshot Advance(
        ManualUpdateOperationSnapshot operation, PublishReleaseStep step, string description, int? progress = null) =>
        AdvanceCore(operation, ManualUpdateOperationType.PublishRelease, step, description, progress);

    /// <summary>Refreshes progress within the current step without advancing that step.</summary>
    public ManualUpdateOperationSnapshot ReportProgress(
        ManualUpdateOperationSnapshot operation, string description, int? progress)
    {
        RequireRunning(operation);
        ArgumentException.ThrowIfNullOrWhiteSpace(description);

        if (operation.Step is null)
        {
            throw new ManualUpdateTransitionException("A step must be selected before reporting progress.");
        }

        if (progress is < 0 or > 100 || (progress.HasValue && operation.Progress > progress))
        {
            throw new ManualUpdateTransitionException("Operation progress must be between 0 and 100 and cannot decrease.");
        }

        return operation with { Description = description, Progress = progress };
    }

    public ManualUpdateOperationSnapshot AppendLog(ManualUpdateOperationSnapshot operation, string line)
    {
        RequireRunning(operation);
        ArgumentException.ThrowIfNullOrWhiteSpace(line);

        return operation with { Logs = [.. operation.Logs, line] };
    }

    public ManualUpdateOperationSnapshot Complete(
        ManualUpdateOperationSnapshot operation, ManualUpdateOperationResult result)
    {
        RequireRunning(operation);
        ArgumentNullException.ThrowIfNull(result);
        EnsureResultType(operation.Type, result);

        var steps = StepsFor(operation);
        if (operation.Step != steps[^1])
        {
            throw new ManualUpdateTransitionException(
                $"Operation '{operation.Type}' cannot complete before its final step.");
        }

        return operation with
        {
            Status = ManualUpdateOperationStatus.Completed,
            Description = $"Completed {operation.Type}.",
            Error = null,
            Result = result,
            RequiresReconciliation = false
        };
    }

    public ManualUpdateOperationSnapshot Fail(
        ManualUpdateOperationSnapshot operation, ManualUpdateError error, bool requiresReconciliation)
    {
        RequireActive(operation);
        ValidateError(error);

        return operation with
        {
            Status = ManualUpdateOperationStatus.Failed,
            Description = $"Failed {operation.Type}.",
            Error = error,
            RequiresReconciliation = requiresReconciliation
        };
    }

    /// <summary>
    /// Persisted Queued/Running operations are interrupted, never resumed implicitly.
    /// </summary>
    public ManualUpdateOperationSnapshot InterruptAfterRestart(ManualUpdateOperationSnapshot operation)
    {
        RequireActive(operation);

        return operation with
        {
            Status = ManualUpdateOperationStatus.Interrupted,
            Description = $"Interrupted {operation.Type}; reconcile actual effects before retry.",
            Error = new ManualUpdateError("Interrupted", "Operation state was not confirmed before restart."),
            RequiresReconciliation = true
        };
    }

    /// <summary>Caller has independently verified it is safe to start a fresh operation.</summary>
    public ManualUpdateOperationSnapshot ConfirmSafeToRetry(ManualUpdateOperationSnapshot operation)
    {
        RequireReconciliation(operation);
        return operation with { RequiresReconciliation = false };
    }

    /// <summary>
    /// Caller supplies the independently verified real outcome after reconciliation.
    /// This never runs an operation or assumes that a crash implies success.
    /// </summary>
    public ManualUpdateOperationSnapshot ConfirmCompletedAfterReconciliation(
        ManualUpdateOperationSnapshot operation, ManualUpdateOperationResult result)
    {
        RequireReconciliation(operation);
        ArgumentNullException.ThrowIfNull(result);
        EnsureResultType(operation.Type, result);

        return operation with
        {
            Status = ManualUpdateOperationStatus.Completed,
            Description = $"Verified {operation.Type} after reconciliation.",
            Error = null,
            Result = result,
            RequiresReconciliation = false
        };
    }

    private static ManualUpdateOperationSnapshot AdvanceCore<TStep>(
        ManualUpdateOperationSnapshot operation,
        ManualUpdateOperationType expectedType,
        TStep step,
        string description,
        int? progress) where TStep : struct, Enum
    {
        RequireRunning(operation);
        ArgumentException.ThrowIfNullOrWhiteSpace(description);

        if (operation.Type != expectedType || !Enum.IsDefined(step))
        {
            throw new ManualUpdateTransitionException("Step does not belong to this operation.");
        }

        var steps = StepsFor(operation);
        var position = Array.IndexOf(steps, operation.Step);
        if (position + 1 >= steps.Length || steps[position + 1] != step.ToString())
        {
            throw new ManualUpdateTransitionException(
                $"Step '{step}' is not the next step of '{operation.Type}'.");
        }

        if (progress is < 0 or > 100 || (progress.HasValue && operation.Progress > progress))
        {
            throw new ManualUpdateTransitionException("Operation progress must be between 0 and 100 and cannot decrease.");
        }

        return operation with
        {
            Step = step.ToString(),
            Description = description,
            Progress = progress
        };
    }

    private static string[] StepsFor(ManualUpdateOperationSnapshot operation) => operation.Type switch
    {
        ManualUpdateOperationType.CheckSource => Enum.GetNames<CheckSourceStep>(),
        ManualUpdateOperationType.PrepareRust => operation.PreparationMode switch
        {
            ManualUpdatePreparationMode.SteamCMD =>
            [
                nameof(PrepareRustStep.Validating),
                nameof(PrepareRustStep.RestoringWorkspace),
                nameof(PrepareRustStep.UpdatingWithSteamCMD),
                nameof(PrepareRustStep.CreatingRustDraft),
                nameof(PrepareRustStep.Verifying)
            ],
            ManualUpdatePreparationMode.KeepCurrent =>
            [
                nameof(PrepareRustStep.Validating),
                nameof(PrepareRustStep.RestoringWorkspace),
                nameof(PrepareRustStep.ReusingCurrentRust),
                nameof(PrepareRustStep.CreatingRustDraft),
                nameof(PrepareRustStep.Verifying)
            ],
            _ => throw new ManualUpdateTransitionException("PrepareRust mode is missing or invalid.")
        },
        ManualUpdateOperationType.ApplyRust => Enum.GetNames<ApplyRustStep>(),
        ManualUpdateOperationType.ApplyOxide => Enum.GetNames<ApplyOxideStep>(),
        ManualUpdateOperationType.PublishRelease => Enum.GetNames<PublishReleaseStep>(),
        _ => throw new ManualUpdateTransitionException("Unknown Manual Update operation type.")
    };

    private static void EnsureResultType(ManualUpdateOperationType type, ManualUpdateOperationResult result)
    {
        var matches = type switch
        {
            ManualUpdateOperationType.CheckSource => result is CheckSourceResult,
            ManualUpdateOperationType.PrepareRust => result is PrepareRustResult,
            ManualUpdateOperationType.ApplyRust => result is ApplyRustResult,
            ManualUpdateOperationType.ApplyOxide => result is ApplyOxideResult,
            ManualUpdateOperationType.PublishRelease => result is PublishReleaseResult,
            _ => false
        };

        if (!matches)
        {
            throw new ManualUpdateTransitionException(
                $"Result '{result.GetType().Name}' does not match operation '{type}'.");
        }
    }

    private static void RequireActive(ManualUpdateOperationSnapshot operation)
    {
        if (operation.Status is not (ManualUpdateOperationStatus.Queued or ManualUpdateOperationStatus.Running))
        {
            throw new ManualUpdateTransitionException("The operation is not active.");
        }
    }

    private static void RequireRunning(ManualUpdateOperationSnapshot operation)
    {
        if (operation.Status != ManualUpdateOperationStatus.Running)
        {
            throw new ManualUpdateTransitionException("Only a running operation may advance or complete.");
        }
    }

    private static void RequireReconciliation(ManualUpdateOperationSnapshot operation)
    {
        if (operation.Status is not (ManualUpdateOperationStatus.Failed or ManualUpdateOperationStatus.Interrupted)
            || !operation.RequiresReconciliation)
        {
            throw new ManualUpdateTransitionException("Operation is not awaiting explicit reconciliation.");
        }
    }

    private static void ValidateError(ManualUpdateError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        ArgumentException.ThrowIfNullOrWhiteSpace(error.Code);
        ArgumentException.ThrowIfNullOrWhiteSpace(error.Message);
    }
}
