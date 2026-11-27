# Iteration 156 — Manual Update Workflow State Machine

## Context

The five Manual Update API commands already have public request contracts, but their workflow and operation lifecycle were not yet modeled. Section 16 of the Release Management architecture requires explicit operator navigation, recoverable durable snapshots, distinct long-running operation types, and no automatic replay after restart.

## Changed

- `RustServer.Control` commit [`3039a9a7`](https://github.com/sysdba925/RustServer.Control/commit/3039a9a7a4024dbe1fa2058dbc12ca70f1ea0279) implements pure Manual Update workflow and operation state machines in Domain/Application, independent of the API.
- Workflow state records WorkflowId, status, current and completed stages, validated source Release, Rust/Oxide versions, prepared workspace and Draft references, typed stage results, operation history and errors. JSON polymorphism supports serializing typed results without a persistence adapter.
- The five operation kinds own distinct IDs, typed ordered step sequences, progress, descriptions, logs, failures, interruptions and typed results. PrepareRust has exclusive SteamCMD/KeepCurrent paths; KeepCurrent retains the source Rust Build ID.
- Stage prerequisites prevent advancing before source validation, Rust preparation and application, and the verified Rust/Oxide Draft metadata required for publication.
- Startup recovery marks unconfirmed queued/running operations Interrupted. Reconciliation and operator-controlled retry require explicit decisions, preserve valid completed work, and never automatically execute Runtime or publication actions.
- An explicit successful Release Apply can invalidate unfinished Manual Update state even for the same published Release; UI stage selection alone never resets it.

## Validation

- .NET 10 solution build passed on Ubuntu and Windows.
- Full `RustServer.Control.Tests` suite: 281 passed, 0 failed.
- OpenAPI generator `--verify` passed: no public HTTP API changes.
- Tests cover guarded transitions, both preparation modes, ordered progress, failures, crash recovery, explicit retry, Release Apply reset semantics, JSON snapshot round-tripping and parity with the existing API enums.

## Deployment impact

None. This change is state modeling only. The five Manual Update command endpoints remain HTTP 501 placeholders. No command handlers, execution, queues, workers, storage adapters, Docker/SteamCMD activity, filesystem changes, or GitHub publication are introduced; Release Apply behavior is unchanged.
