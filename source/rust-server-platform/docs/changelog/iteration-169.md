# Iteration 169 — Manual Update Rust preparation and application (Web Part 2A)

## Goal

Connect the approved Update Rust and Apply Rust stages to the existing durable RustServer.Control Manual Update workflow without changing Release Apply or starting the Oxide/publication phases.

## Added and updated

- `RustServer.Web/develop` adds the published PrepareRust and ApplyRust commands to the existing Manual Update API client. PrepareRust submits exactly `{ "mode": "steamCMD" }` or `{ "mode": "keepCurrent" }`; ApplyRust submits an empty JSON body.
- Update Rust offers both preparation modes. SteamCMD updates only a clean Workspace and creates a Rust Draft; keepCurrent reuses the applied Release's clean Rust archive. Neither path is displayed as modifying Runtime during preparation.
- Apply Rust remains a separate mandatory operation for either preparation mode. The UI checks `GET /api/server/status` before submission and blocks Apply when the game server is running; Control's stopped-Runtime validation and file verification remain authoritative.
- Extended the Part 1 Manual Update polling and durable restoration to CheckSource, PrepareRust and ApplyRust without a second frontend workflow engine. Stage-specific operation steps, descriptions, progress (including indeterminate progress), logs and structured errors are shown from Control responses.
- Server-reported `completedStages`, `currentStage`, stage results, Rust Build ID, Workspace and Draft references govern stage presentation and action readiness. Completed results are restored after reload; failed/interrupted operations remain blocked pending backend-authorized recovery. Stage navigation stays manual.

## Current capability

An operator can validate Source, prepare a Rust Draft using SteamCMD or the already applied clean archive, and explicitly apply/verify the prepared Rust against a stopped Runtime. Progress and durable operation history remain inspectable after reopening the page. Release Apply still uses its original Normal/Advanced, polling, Reset and completion handling.

## Deliberately deferred

- Oxide Versions, ApplyOxide, Create Release, Discard, operation cancellation, and runtime test controls remain outside Part 2A.
- The UI does not automatically restart, retry, roll back, or mark Apply Rust complete after keepCurrent preparation. Server status is a UX preflight, not a substitute for Control validation.
- During a restored in-progress PrepareRust operation, the selected mode is not part of the public running OperationResponse; the UI waits for the persisted PrepareRust result rather than inventing its value.

## Validation

- Read `RustServer.Web/AGENTS.md`, the current Control `openapi.json` and `docs/api-contract.md`, Platform Release Management architecture section 16 and the approved `workspace-v1/manual-update.html` prototype.
- Added focused tests for both request modes, empty Apply Rust body, server-stopped preflight, successful Rust preparation and verification, keepCurrent's required Apply Rust stage, active-operation restoration and failed-operation blocking.
- [GitHub Actions Web checks run 41923080168](https://github.com/sysdba925/RustServer.Web/actions/runs/41923080168) **passed** on Node.js 22: `npm ci`, then `npm run check` (lint, TypeScript, Vitest and production build). 49 test files and **348/348 tests passed**; lint reported 0 errors and 8 non-blocking warnings. Production build passed.
- CI tests mock backend calls; no live SteamCMD or Docker Runtime application was executed in this iteration.

## Decisions

- Reuse the existing Manual Update state/polling component and direct Control API calls; do not introduce an independent frontend workflow/state machine.
- Keep server-persisted stage readiness and terminal errors authoritative; never infer success or allow a blind retry from local UI state.

## Commits

- RustServer.Web/develop: [`46dafe58`](https://github.com/sysdba925/RustServer.Web/commit/46dafe582b9c84f0bf80f5ad746d3d347179f637).
