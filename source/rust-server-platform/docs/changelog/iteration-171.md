# Iteration 171 — Update Management final UX integration (Web)

## Goal

Finish the approved workspace-v1 interaction boundaries for Manual Update and Release Apply without replacing their existing operation handling, changing Control, or introducing cancellation or rollback behavior.

## Added and updated

- Wired Manual Update **Discard preparation** to the published bodyless `POST /api/releases/management/discard` endpoint. Confirmation describes removal of unpublished preparation, not installed Runtime files. A successful Control response replaces the displayed persisted workflow; HTTP 409 preserves the existing state and directs operators whose Runtime changed to Release Apply.
- Moved **Emergency Reset** out of the global Update Management header into Release Apply, retaining the existing `POST /api/releases/apply/reset` request, confirmation, polling/session behavior and backend 409 handling. Reset clears only the Release Apply attempt and never rolls back Runtime or changes Manual Update.
- Kept Exit in the common workspace header. The confirmation explains that ongoing backend operations continue after leaving. Exiting never invokes Discard, Reset or Cancel.
- Before a deliberate Release Apply request, Web reads `GET /api/releases/management/state` and warns when there is unfinished Manual Update progress that a **successful** Release Apply may invalidate. An unavailable Manual state blocks installation rather than silently bypassing the warning. Existing Normal/Advanced/replace-attempt behavior remains in place.
- Switching update-mode tabs leaves both workflows unchanged; returning to Manual Update re-reads its persisted workflow without automatically invoking Check State. Failed Release Apply does not imply Manual progress was reset.
- Added a compact **Server testing** section to Manual Update using existing Control `GET /api/server/status`, `POST /api/server/start` and `POST /api/server/stop` endpoints. Buttons require explicit confirmation, are gated against active Manual/Release Apply mutations and unverified status, and re-read the actual server state after requests. The UI displays request/status errors and records no Test Passed flag.

## Current capability

An operator can deliberately prepare, inspect, test and publish through Manual Update; discard unpublished preparation when Control permits it; use the existing Release Apply flow with an invalidation warning and localized Emergency Reset; or leave the workspace without cancelling backend work. Server data, operation completion, Discard results and release-application outcomes remain owned by Control.

## Deliberately deferred

- No frontend Cancel Operation endpoint, automated rollback, runtime restoration, automatic server restart, or implicit Check State/Discard/Reset on navigation.
- No live Docker/SteamCMD/GitHub integration testing in this iteration. Backend validation remains authoritative; a failed or ambiguous mutation is not treated as success.
- Explicit server test approval is not recorded; starting/stopping Rust does not mark gameplay verification passed.

## Validation

- Read `RustServer.Web/AGENTS.md`, current `RustServer.Control/openapi.json`, `RustServer.Control/docs/api-contract.md`, Platform `rust-server-update-management-ui-spec.md`, Release Management architecture section 16 and both approved workspace-v1 Manual Update/Release Apply prototypes.
- Added focused HTTP/React tests for Discard success and 409, Release Apply Reset success and 409, Exit during an active operation, tab-switch persistence, Manual invalidation warning, rejection when Manual state cannot be read, successful and failed Release Apply re-entry, Start/Stop confirmations and refresh, server errors, and persisted state restoration.
- [GitHub Actions run 41928691316](https://github.com/sysdba925/RustServer.Web/actions/runs/41928691316) passed for final Web commit `fe22ff70`: Node.js 22, `npm ci`, then `npm run check` (lint, TypeScript, Vitest, production build). **49 test files, 380/380 tests passed**; lint had **0 errors and 9 non-blocking warnings**; production build passed.
- No separate local `npm run check` was executed; the Node.js 22 GitHub Actions job executed the full repository script. No real server mutation, release publication or Docker integration was attempted.

## Decisions

- Continue using existing Manual Update operation polling and the existing Release Apply implementation; only add UI boundary actions and read-only preflight at application intent.
- Preserve Control's authority for reset/discard rejection and installed Runtime state. Do not simulate clean-up, rollback or cancellation.
- Keep the shared header reserved for workspace Exit, with workflow-specific destructive commands inside their own workflow.

## Commits

- Web implementation: [`c8656693`](https://github.com/sysdba925/RustServer.Web/commit/c8656693661c17d36eeedae9fdb813230e201456).
- Focused test fix: [`c4a55474`](https://github.com/sysdba925/RustServer.Web/commit/c4a5547472f870325dd797c204a6b069a8d27314).
- Final Web HEAD (warning-button styling): [`fe22ff70`](https://github.com/sysdba925/RustServer.Web/commit/fe22ff70a26b29d232835826b0622afd439ecf4c).
