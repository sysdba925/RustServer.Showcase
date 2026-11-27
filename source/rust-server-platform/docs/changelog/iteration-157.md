# Iteration 157 — Manual Update durable command orchestration

## Context

The Manual Update workflow and five operation state machines existed in Domain/Application, but were not connected to durable infrastructure, shared mutation coordination or HTTP status reading.

## Changed

- `RustServer.Control` commit [`19030bde`](https://github.com/sysdba925/RustServer.Control/commit/19030bde1ad3c225145748509afe2a514caf2ef5) adds CheckSource, PrepareRust, ApplyRust, ApplyOxide and PublishRelease application command handlers and a common orchestrator with an execution-port boundary.
- Introduces a single durable `manual-update/workflow.json` under the configured Release Apply state root. Atomic flush-and-rename writes and a cross-process file lock serialize snapshot updates. The same document stores workflow, results, progress, errors, drafts, operation history and archived history.
- Reads the existing installed Release `ManualUpdateResetEpoch` as the authority for successful Release Apply invalidation, including reapplying the same pair. Unfinished workflows are reset without erasing historical operations; previously active operations are archived as Interrupted.
- Hosted startup recovery reconciles persisted queued/running Manual Update operations as Interrupted and restores shared operation lookup. Explicit operator reconciliation and retry use a new operation identity; no automatic execution or replay occurs.
- Manual Update reservations share `IOperationStore` mutation arbitration with Release Apply, Rust/Oxide updates and wipe. An operation becomes eligible for HTTP 202 only after its queue record is durable and a registered real execution port accepts it.
- `GET /api/releases/management/state` now returns the durable workflow. `GET /api/operations/{id}` also resolves Manual Update history, retaining the existing response fields for other operation kinds and adding optional workflow details.
- The five Manual Update POST commands remain HTTP 501 while no real execution adapters exist. Two required request bodies can return HTTP 400 on invalid input. Auxiliary state-independent Manual Update routes remain unchanged.
- The KeepCurrent path gains an explicit verification-only stage transition to avoid redundant Rust Runtime file replacement; it is not connected to an executor or the HTTP API.
- Regenerates `openapi.json` and `docs/api-contract.md` from the production API.

## Validation

- .NET 10 solution build passed on Ubuntu and Windows, without warnings.
- Full `RustServer.Control.Tests` suite: 304 passed, 0 failed, including persistence, concurrency, restart recovery, Release Apply reset, HTTP mapping and unchanged legacy operations.
- OpenAPI regeneration and `--verify` passed.

## Deployment impact

The durable workflow requires `RUSTSERVER_RELEASE_APPLY_STATE_ROOT`. The feature fails visibly if persistence is unconfigured or corrupted; existing records are not silently overwritten. No SteamCMD, Docker, archive, Oxide installer, GitHub publication, new queues, workers or real command executors are implemented. Existing Release Apply behavior remains unchanged.
