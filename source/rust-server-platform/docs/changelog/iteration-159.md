# Iteration 159 — Manual Update GoF State Pattern

## Context

Manual Update's durable five-stage workflow was already implemented, including Command Handlers, an orchestrator, CheckSource worker and the operation lifecycle machine. Stage prerequisites, result handling and next-stage decisions were centralized across `ManualUpdateWorkflowGuards`, `ManualUpdateWorkflowResults` and `ManualUpdateWorkflowStateMachine`.

## Changed

- `RustServer.Control` implementation commit [`25043b0c`](https://github.com/sysdba925/RustServer.Control/commit/25043b0c1a9fa3e0409d48e1d6d500db8f189510) introduces a conventional `ManualUpdateContext`, `IManualUpdateState`, and five concrete workflow states: `SourceState`, `UpdateRustState`, `ApplyRustState`, `OxideState`, `CreateReleaseState`.
- Each state owns its operation identity, stage prerequisites, successful-result validation/metadata updates and permitted successor. Terminal publication remains at `CreateReleaseState`. No following operation is automatically dispatched.
- The Context reconstructs the executable state from the ordered, persisted `CompletedStages` sequence. `CurrentStage` remains an independent UI navigation field; no CLR object or concrete state type is persisted.
- The existing `ManualUpdateWorkflowStateMachine` remains a compatibility facade for operation lifecycle, durable history, recovery, retry, UI navigation and Release Apply invalidation. Stage-specific centralized result logic was removed; shared exclusivity and format checks remain common.
- The existing operation state machine, CheckSource execution, Command Handlers, orchestration, mutation reservation, persistence document format, KeepCurrent Runtime semantics, HTTP API, Runtime/SteamCMD/Oxide/GitHub execution and OpenAPI artifacts remain unchanged.
- Added and expanded tests for concrete state selection, stage ordering, persisted reconstruction independent of UI navigation, rejection of invalid transitions, failed/interrupted retry, terminal publication and KeepCurrent.

## Validation

- A temporary GitHub Actions verification branch was used because the base `164bf114` itself fails to compile in the .NET 10 SDK: `CheckSourceException` inherits from sealed `InvalidDataException` (CS0509). An `IOException` inheritance substitution was used **only** for the verification branch; it was not included in the implementation commit.
- With that temporary compilation workaround, Linux solution build, Linux x64 Launcher build and Windows build passed. All 65 tests in the focused Manual Update run excluding the pre-existing CheckSource execution integration failures passed, and generated OpenAPI `--verify` passed. [CI verification run 41868259187](https://github.com/sysdba925/RustServer.Control/actions/runs/41868259187).
- The full test run on the verification branch completed with 310 passed, 8 failed of 318. A control run against the base `164bf114` with the same temporary compilation workaround had 306 passed, 7 failed of 313; all 7 base failures were CheckSource HTTP/integration or stale stub expectations. One further CheckSource HTTP test also failed on the candidate; it was not established as a state refactor regression. The full suite therefore **did not pass**.
- No unrelated fixes, CI workflow edits or temporary compilation changes were carried into the implementation commit.

## Deployment impact

No new configuration, persistence format, database, service dependency, HTTP contract or executable operation. Existing persisted workflows remain represented by the original snapshot schema.
