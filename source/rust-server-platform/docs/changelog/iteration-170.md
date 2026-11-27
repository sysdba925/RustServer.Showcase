# Iteration 170 — Manual Update Oxide and publication UI (Web Part 2B)

## Goal

Complete the Oxide and Create Release stages in the existing RustServer.Web full-screen Manual Update workspace, with persisted Control operations as the source of truth. Preserve Release Apply and defer destructive recovery/cancellation controls.

## Added and updated

- Added the current Control `GET /api/releases/management/oxide/versions`, `POST /api/releases/management/oxide/apply` and `POST /api/releases/management/publish` contracts to the existing Manual Update API client. ApplyOxide submits the selected `tagName` as `oxideVersionId`; PublishRelease submits an empty JSON object.
- Oxide versions load only when the operator explicitly clicks Load Versions or Refresh. The list shows tag, publication date, declared Rust client version, Linux archive availability, and prerelease status, with loading, empty and error feedback. `Declared` is clearly labelled untested; missing compatibility becomes Unknown.
- Oxide selection is restricted to a returned version with an available Linux archive. ApplyOxide requires the persisted Oxide stage to be ready and performs a server-stopped UX preflight via existing `GET /api/server/status`, while Control remains authoritative. Successful application displays the verified Oxide Draft and highlights Create Release without automatic navigation.
- Create Release checks the persisted CreateRelease stage, confirmed applied Rust/Oxide pair and both Draft metadata before enabling the action. It requires an explicit operator confirmation, displays the expected separate `rust.zip`, `oxide.zip`, `manifest.json` assets, and submits PublishRelease without an artificial server-stopped prerequisite.
- Expanded the existing Manual Update operation polling and durable `operationHistory` restoration to ApplyOxide and PublishRelease. Displayed stages, descriptions, real/indeterminate progress, logs, verification, and detailed backend errors are all server-derived. The new Release ID is shown only after persisted CreateRelease completion.
- Fixed Part 2A stale workflow authorization: a failed workflow state refresh preserves older values for inspection but blocks all mutating commands until an authoritative refresh succeeds. An accepted operation ID remains tracked after a failed state read. Operation/request errors stay associated with their stage, while workflow-loading errors are distinct.

## Current capability

The operator can run Check State, prepare and apply Rust, explicitly load/select/apply Oxide, and confirm publication of the verified Rust/Oxide pair. The UI restores the five operations from Control and does not infer progress, success, installed state or testing results from local UI state.

## Deliberately deferred

- Discard, Reset, Cancel Operation and server Start/Stop testing controls are not implemented in Manual Update. No automatic retry, rollback, application, server start/restart, or navigation is introduced.
- Published metadata and OpenAPI represent declared compatibility, not verified gameplay compatibility. Web cannot claim that the server passed testing.
- No live GitHub release publication, external Oxide download, SteamCMD update or Docker Runtime operation was performed in CI; those require integration/environment validation.

## Validation

- Reviewed `RustServer.Web/AGENTS.md`, `RustServer.Control/openapi.json`, `RustServer.Control/docs/api-contract.md`, the approved Platform `workspace-v1/manual-update.html` prototype and Release Management architecture section 16.
- Added focused API, presentation and UI tests covering explicit loading/refresh, exact `tagName`, unavailable Linux archives and Unknown compatibility, ApplyOxide stopped-server checks, publication confirmation/success/failure, active-operation restoration, stale workflow authorization, accepted-operation tracking and stage-specific errors.
- [GitHub Actions Web checks run 41925986990](https://github.com/sysdba925/RustServer.Web/actions/runs/41925986990) passed on Node.js 22: `npm ci`, then `npm run check` (lint, TypeScript, Vitest and production build). **49 test files, 365/365 tests passed**, lint 0 errors and 8 non-blocking warnings, production build passed.
- Initial run 41925592670 had one incorrect test assertion expecting the idle Update Rust button label during an active preparation. The test was corrected without changing execution behavior, and the final run passed.

## Decisions

- Keep Manual Update inside the existing Web feature and reuse a single polling loop for all five backend operations. No new frontend state machine, backend endpoint or infrastructure abstraction.
- Treat a failed workflow refresh as untrusted for authorization while preserving durable values for inspection; do not lose an accepted operation ID.
- Treat publication as an explicit operator choice; game-server-stopped preflight applies to ApplyOxide, not to PublishRelease.

## Commits

- Web implementation: [`1b484f09`](https://github.com/sysdba925/RustServer.Web/commit/1b484f09024bb2c4a8d63e211b6d383cf3437715).
- Focused test fix and final Web HEAD: [`0b4c5095`](https://github.com/sysdba925/RustServer.Web/commit/0b4c509581358221d534c7202c88eed66169249c).
