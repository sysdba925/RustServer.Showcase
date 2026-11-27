# Iteration 165 — Manual Update Discard Draft

## Scope

Implement `POST /api/releases/management/discard` in `RustServer.Control`, [commit `20b837c0`](https://github.com/sysdba925/RustServer.Control/commit/20b837c0653316b032694502a1beb05a3c767197), to abandon an unpublished Manual Update workflow **only when its operations have not modified Rust Runtime**.

## Implementation

- The existing Manual Update Orchestrator rejects an active shared server mutation. The durable workflow store rejects any queued/running Manual Update operation under its existing exclusive workflow-file lock, so cleanup cannot race a transition by another Manual Update command.
- After a completed ApplyRust/ApplyOxide operation, a mutating step or a reconciliation-required Runtime operation, Discard returns `409 Conflict` explaining that the operator must restore a published version using Release Apply. Artifacts and workflow remain unchanged.
- Without Runtime mutation, the workflow store derives operation-specific workspace and unpublished draft directories from operation IDs in the current workflow history using the existing `ReleaseApplyFileLayout`. It checks configured directory boundaries, exact saved artifact references and recursive symbolic links on target directories before deleting them. Only these operation-specific directories are deleted. Other workflows' files, the cached Source archive, installed Release record and Runtime are untouched.
- Cleanup is performed before an atomic durable reset under the same workflow lease. The new workflow has a new ID and the initial `Source / Idle` state; previous operation history remains accessible as archived operation records. Failed pre-Runtime operations do not block Discard. Repeated Discard of an empty workflow is safe.
- A cleanup error surfaces as `503 Service Unavailable`, without persisting a successful reset, so the operator can repeat the cleanup after fixing the problem. Filesystem deletion itself is not transactionally reversible; partial cleanup may occur on an I/O error, while the original durable workflow remains for recovery.
- The endpoint now returns `200` with the new `ManualUpdateWorkflowStateResponse`, `409` for conflicts and `503` for cleanup failures. Generated `openapi.json` and `docs/api-contract.md` reflect this. Removed the obsolete `501` stub test entry.
- Two focused API cases cover a safe failed ApplyRust that did not change Runtime, deleting only current unpublished artifacts and preserving Source/Runtime/installed Release, and a conflict after completed ApplyRust that preserves all artifacts.

## Validation

- The Linux CI test suite passed all **301 tests** on the first implementation commit; Linux Release build, Launcher and OpenAPI `--verify` also passed. The final commit additionally narrows shared Draft directory validation to its root to avoid inspecting unrelated workflows' contents.
- Final-commit GitHub Actions run: [41904613367](https://github.com/sysdba925/RustServer.Control/actions/runs/41904613367).

## Non-goals

No new queues, workers, background cleanup, Runtime mutation, automatic rollback, ApplyOxide, PublishRelease or GitHub publication. No modifications to `AGENTS.md` or architectural contracts.
