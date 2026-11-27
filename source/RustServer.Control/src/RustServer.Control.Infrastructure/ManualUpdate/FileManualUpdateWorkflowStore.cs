using System.Text.Json;
using RustServer.Control.Application.ManualUpdate;
using RustServer.Control.Domain.ManualUpdate;
using RustServer.Control.Domain.ReleaseApply;
using RustServer.Control.Infrastructure.ReleaseApply;

namespace RustServer.Control.Infrastructure.ManualUpdate;

/// <summary>
/// A single durable workflow document, protected by an OS-level file lock and
/// replaced atomically. The Release Apply installation epoch invalidates an
/// unfinished workflow without modifying Release Apply execution.
/// </summary>
public sealed class FileManualUpdateWorkflowStore : IManualUpdateWorkflowStore
{
    private const int FormatVersion = 1;
    private readonly string _path;
    private readonly string _lockPath;
    private readonly string _installedReleasePath;
    private readonly ManualUpdateWorkflowStateMachine _machine;
    private readonly ReleaseApplyOptions _options;
    private readonly ReleaseApplyFileLayout _layout;

    public FileManualUpdateWorkflowStore(
        ReleaseApplyOptions options,
        ManualUpdateWorkflowStateMachine machine)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(machine);

        _machine = machine;
        _options = options;
        _layout = new ReleaseApplyFileLayout(options);
        if (string.IsNullOrWhiteSpace(options.StateRoot))
        {
            _path = string.Empty;
            _lockPath = string.Empty;
            _installedReleasePath = string.Empty;
            return;
        }

        if (!Path.IsPathFullyQualified(options.StateRoot))
        {
            throw new ArgumentException("Manual Update state root must be absolute.", nameof(options));
        }

        var stateRoot = Path.GetFullPath(options.StateRoot);
        var directory = Path.Combine(stateRoot, "manual-update");
        _path = Path.Combine(directory, "workflow.json");
        _lockPath = Path.Combine(directory, ".workflow.lock");
        _installedReleasePath = Path.Combine(stateRoot, "installed-release.json");
    }

    public async Task<ManualUpdateWorkflowSnapshot> LoadAsync(
        CancellationToken cancellationToken = default)
    {
        using var lease = await LockAsync(cancellationToken);
        return ReadAndReconcile().Workflow;
    }

    public async Task<ManualUpdateWorkflowSnapshot> ChangeAsync(
        Func<ManualUpdateWorkflowSnapshot, ManualUpdateWorkflowSnapshot> change,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(change);

        using var lease = await LockAsync(cancellationToken);
        var document = ReadAndReconcile();
        var updated = change(document.Workflow);
        ArgumentNullException.ThrowIfNull(updated);

        if (updated.WorkflowId != document.Workflow.WorkflowId)
        {
            throw new InvalidOperationException("A command must not silently replace the workflow identity.");
        }

        ValidateSnapshot(updated);
        if (!ReferenceEquals(updated, document.Workflow))
        {
            Persist(document with { Workflow = updated });
        }

        return updated;
    }

    public async Task<ManualUpdateOperationSnapshot?> FindOperationAsync(
        Guid operationId, CancellationToken cancellationToken = default)
    {
        using var lease = await LockAsync(cancellationToken);
        var document = ReadAndReconcile();

        return document.Workflow.OperationHistory
            .Concat(document.ArchivedOperations)
            .FirstOrDefault(operation => operation.OperationId == operationId);
    }

    /// <summary>Writes the installed pair without triggering Manual Update reset, then completes the workflow.</summary>
    public async Task<ManualUpdateWorkflowSnapshot> CompletePublishedAsync(
        Guid operationId, ReleasePackage release, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(release);
        using var lease = await LockAsync(cancellationToken);
        var document = ReadAndReconcile();
        var current = document.Workflow.OperationHistory.LastOrDefault();
        if (current is not { Type: ManualUpdateOperationType.PublishRelease,
            Status: ManualUpdateOperationStatus.Running } ||
            current.OperationId != operationId || document.AppliedReleaseEpoch is not { } epoch)
        {
            throw new ManualUpdateTransitionException(
                "Only a running PublishRelease with an installed source may update the installed pair.");
        }

        // Validate the final state before making any installed-record change.
        var completed = _machine.CompleteOperation(
            document.Workflow, operationId, new PublishReleaseResult(release.ReleaseId));
        ValidateSnapshot(completed);

        // Installed first, workflow second. An interrupted save requires reconciliation,
        // never a falsely completed publication. Preserve the Release Apply epoch.
        await new FileReleaseApplyCommitter(_options).CommitManualPublicationAsync(
            release, operationId, epoch, cancellationToken);
        Persist(document with { Workflow = completed });
        return completed;
    }

    /// <summary>
    /// Cleanup and durable reset share the same workflow file lock as operation submissions.
    /// On failure the old workflow remains saved and the deletion can be retried.
    /// </summary>
    public async Task<ManualUpdateWorkflowSnapshot> DiscardAsync(
        CancellationToken cancellationToken = default)
    {
        using var lease = await LockAsync(cancellationToken);
        var document = ReadAndReconcile();
        var state = document.Workflow;

        if (state.OperationHistory.Any(op =>
                op.Status is ManualUpdateOperationStatus.Queued or ManualUpdateOperationStatus.Running))
        {
            throw new ManualUpdateTransitionException(
                "A queued or running Manual Update operation must finish before Discard.");
        }

        if (state.CompletedStages.Contains(ManualUpdateStage.ApplyRust) ||
            state.StageResults.ApplyRust is not null ||
            state.StageResults.ApplyOxide is not null ||
            state.OperationHistory.Any(op =>
                (op.Type is ManualUpdateOperationType.ApplyRust or ManualUpdateOperationType.ApplyOxide) &&
                (op.Status == ManualUpdateOperationStatus.Completed ||
                 op.RequiresReconciliation ||
                 op.Step is nameof(ApplyRustStep.ApplyingWorkspaceToRuntime) or
                     nameof(ApplyRustStep.VerifyingBuild) or
                     nameof(ApplyOxideStep.ApplyingToRuntime) or
                     nameof(ApplyOxideStep.VerifyingAndRetainingArchive))))
        {
            throw new ManualUpdateTransitionException(
                "Manual Update has modified or may have modified Runtime. " +
                "Use the existing Release Apply workflow to restore a published version.");
        }

        var rust = state.OperationHistory.Where(op => op.Type == ManualUpdateOperationType.PrepareRust).ToArray();
        var oxide = state.OperationHistory.Where(op => op.Type == ManualUpdateOperationType.ApplyOxide).ToArray();
        var operations = rust.Concat(oxide).ToArray();
        var targets = new List<string>();

        if (operations.Length > 0)
        {
            _options.Validate();
            ReleaseFileSafety.RequireDisjoint(_options.RuntimeRoot, _options.WorkspaceRoot);
            ReleaseFileSafety.RequireDisjoint(_options.RuntimeRoot, _options.CacheRoot);
            ReleaseFileSafety.RequirePlainDirectory(_options.WorkspaceRoot);
            ReleaseFileSafety.RequirePlainDirectory(_options.CacheRoot);
            var draftRoot = Path.Combine(_options.CacheRoot, "manual-update-drafts");
            if (Directory.Exists(draftRoot))
            {
                ReleaseFileSafety.RequirePlainDirectory(draftRoot);
            }
            else if (File.Exists(draftRoot))
            {
                throw new InvalidDataException("Manual Update draft root is not a directory.");
            }

            foreach (var op in operations)
            {
                if (op.WorkflowId != state.WorkflowId || op.OperationId == Guid.Empty)
                {
                    throw new InvalidDataException("Discard found an invalid workflow operation ID.");
                }

                var workspace = _layout.AttemptDirectory(op.OperationId);
                var drafts = Path.Combine(draftRoot, op.OperationId.ToString("N"));
                ValidateCleanupDirectory(workspace);
                ValidateCleanupDirectory(drafts);
                targets.Add(workspace);
                targets.Add(drafts);
            }
        }

        var draftsBase = Path.Combine(_options.CacheRoot, "manual-update-drafts");
        if (state.PreparedRustWorkspaceReference is not null &&
            !rust.Any(op => SamePath(state.PreparedRustWorkspaceReference,
                _layout.RustWorkspace(op.OperationId))) ||
            state.StageResults.PrepareRust is { } prepared &&
            !rust.Any(op => SamePath(prepared.PreparedWorkspaceReference,
                    _layout.RustWorkspace(op.OperationId)) &&
                SamePath(prepared.RustDraft.Reference,
                    Path.Combine(draftsBase, op.OperationId.ToString("N"), "rust.zip"))) ||
            state.Drafts.Rust is { } rustDraft &&
            !rust.Any(op => SamePath(rustDraft.Reference,
                Path.Combine(draftsBase, op.OperationId.ToString("N"), "rust.zip"))) ||
            state.Drafts.Oxide is { } oxideDraft &&
            !oxide.Any(op => SamePath(oxideDraft.Reference,
                Path.Combine(draftsBase, op.OperationId.ToString("N"), "oxide.zip"))))
        {
            throw new InvalidDataException("Discard found unsafe or mismatched artifact references.");
        }

        if (state.SourceRelease is { } source &&
            targets.Any(path => IsInside(source.CleanRustArchiveReference, path)))
        {
            throw new InvalidDataException("Discard must preserve the original clean Source archive.");
        }

        // All paths, identities and recursive symlinks are validated before deletion.
        foreach (var path in targets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }

        var reset = _machine.Create(Guid.NewGuid());
        Persist(document with
        {
            Workflow = reset,
            ArchivedOperations = [.. document.ArchivedOperations, .. state.OperationHistory]
        });
        return reset;
    }

    private static void ValidateCleanupDirectory(string path)
    {
        if (Directory.Exists(path))
        {
            ReleaseFileSafety.RejectLinksRecursive(path);
        }
        else if (File.Exists(path))
        {
            throw new InvalidDataException($"Discard target is not a directory: '{path}'.");
        }
    }

    private static bool SamePath(string path, string expected) =>
        Path.IsPathFullyQualified(path) &&
        string.Equals(Path.GetFullPath(path), Path.GetFullPath(expected),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private static bool IsInside(string path, string directory) =>
        SamePath(path, directory) ||
        Path.IsPathFullyQualified(path) && Path.GetFullPath(path).StartsWith(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)) + Path.DirectorySeparatorChar,
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private ManualUpdateDocument ReadAndReconcile()
    {
        var epoch = ReadReleaseApplyEpoch();
        var document = LoadDocument();
        if (document is null)
        {
            document = new ManualUpdateDocument(
                FormatVersion, epoch, _machine.Create(Guid.NewGuid()), []);
            Persist(document);
            return document;
        }

        ValidateSnapshot(document.Workflow);
        if (document.AppliedReleaseEpoch == epoch)
        {
            return document;
        }

        var next = _machine.InvalidateAfterSuccessfulReleaseApply(
            document.Workflow, Guid.NewGuid());
        var archived = next.WorkflowId == document.Workflow.WorkflowId
            ? document.ArchivedOperations
            : [.. document.ArchivedOperations,
                .. _machine.ArchiveAfterSuccessfulReleaseApply(document.Workflow)];

        var reconciled = document with
        {
            AppliedReleaseEpoch = epoch,
            Workflow = next,
            ArchivedOperations = archived
        };

        Persist(reconciled);
        return reconciled;
    }

    private ManualUpdateDocument? LoadDocument()
    {
        if (!File.Exists(_path))
        {
            return null;
        }

        try
        {
            using var stream = File.OpenRead(_path);
            var document = JsonSerializer.Deserialize<ManualUpdateDocument>(stream);
            if (document is null || document.FormatVersion != FormatVersion ||
                document.Workflow is null || document.ArchivedOperations is null)
            {
                throw new InvalidDataException("Manual Update state has an invalid format or missing data.");
            }

            return document;
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException(
                $"Manual Update workflow '{_path}' is corrupt; operator intervention is required.",
                exception);
        }
    }

    private void ValidateSnapshot(ManualUpdateWorkflowSnapshot snapshot)
    {
        try
        {
            _machine.SelectStage(snapshot, snapshot.CurrentStage);
        }
        catch (Exception exception) when (
            exception is ManualUpdateTransitionException or
                NullReferenceException or ArgumentNullException)
        {
            throw new InvalidDataException(
                $"Manual Update workflow '{_path}' has inconsistent state; it was not reset.",
                exception);
        }
    }

    private Guid? ReadReleaseApplyEpoch()
    {
        if (!File.Exists(_installedReleasePath))
        {
            return null;
        }

        try
        {
            using var stream = File.OpenRead(_installedReleasePath);
            using var json = JsonDocument.Parse(stream);
            var root = json.RootElement;

            if (!root.TryGetProperty("ManualUpdateResetEpoch", out var property) ||
                !property.TryGetGuid(out var epoch) || epoch == Guid.Empty)
            {
                throw new InvalidDataException(
                    "Installed Release record has no valid ManualUpdateResetEpoch.");
            }

            return epoch;
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException(
                "Installed Release record is corrupt; Manual Update cannot reconcile it.",
                exception);
        }
    }

    private void Persist(ManualUpdateDocument document)
    {
        var directory = Path.GetDirectoryName(_path)!;
        var temporary = Path.Combine(directory, ".workflow-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(
                temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, document);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporary, _path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }

    private async Task<FileStream> LockAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(_path))
        {
            throw new ArgumentException(
                "RUSTSERVER_RELEASE_APPLY_STATE_ROOT is required for Manual Update state.",
                nameof(ReleaseApplyOptions.StateRoot));
        }

        Directory.CreateDirectory(Path.GetDirectoryName(_lockPath)!);
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return new FileStream(
                    _lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException exception) when (
                !cancellationToken.IsCancellationRequested &&
                (OperatingSystem.IsWindows()
                    ? (exception.HResult & 0xffff) is 32 or 33
                    : exception.HResult is 11 or 35)) // Unix EWOULDBLOCK/EAGAIN
            {
                await Task.Delay(25, cancellationToken);
            }
        }
    }

    private sealed record ManualUpdateDocument(
        int FormatVersion,
        Guid? AppliedReleaseEpoch,
        ManualUpdateWorkflowSnapshot Workflow,
        IReadOnlyList<ManualUpdateOperationSnapshot> ArchivedOperations);
}
