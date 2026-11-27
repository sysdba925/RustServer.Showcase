# Iteration 172 — Shared Update Management operation overlay (Web)

## Goal

Give operators a single, minimizable view of in-flight Manual Update, Release Apply and server-testing requests across Update Management tabs. Keep existing backend operation lifecycles and polling in their owning components.

## Added and updated

- Added `OperationOverlay` as a compact, persistent, bottom-corner activity surface in the existing full-screen workspace. Expanded mode shows operation name, status, description, available real progress, step, operation ID, error and an expandable log viewer; Minimize retains a concise status indicator. The overlay also links back to its operation's owning tab.
- Manual Update retains its existing `GET /api/operations/{id}` polling. The Manual panel is mounted, but visually hidden, while Release Apply is selected; it makes one initial authoritative workflow read so persisted active Manual operations can be restored after a reload without a second poller.
- Release Apply retains its existing task polling via `GET /api/releases/apply/operations/{operationId}`. The overlay derives active/terminal status from the actual task/session response and never substitutes fabricated percentage progress. When only a persisted running Release Apply session is known after reload, it states that the saved session does not expose an operation ID and does not invent a polling target.
- Start/Stop Server uses the original `POST /api/server/start` and `POST /api/server/stop` HTTP calls. Their in-flight status and confirmed success or error remain visible when switching tabs. These requests use indeterminate progress and no synthetic operation ID or durable poller.
- Lifted only presentation/activity state to `UpdateManagementPage` to prevent Release Apply and Manual Update mutating commands from conflicting across tabs (including during Start/Stop). Mutating buttons such as Release Apply and Reset are disabled while a sibling mutation is active, while tab navigation, stage inspection and read-only Release listing/state refresh remain available.
- Successful Manual Discard clears obsolete per-stage request errors and acknowledgement state. The overlay reports a confirmed Discard success, backend 409 rejection, or unknown outcome separately; it never labels an unverified response as successful or implies Runtime rollback.

## Current capability

Operators can move between Manual Update and Release Apply while backend work runs, minimize or expand a continuously visible operation panel, inspect available logs, and understand why competing mutations cannot start. Real durable Manual operation IDs are restored and polled from Control workflow history. Server Start/Stop activity lasts only for the current Web session/request and does not claim persistence.

## Deliberately deferred

- No new backend endpoints, operation cancellation, workflow engine, polling loop or automatic retry/rollback. Existing Control API errors (including HTTP 409) remain authoritative.
- Start/Stop HTTP requests are not restored after browser reload because Control does not publish a durable Start/Stop operation identifier. Persisted Release Apply sessions do not expose a running task ID and therefore cannot be resumed with task polling without an identifier from the existing workflow.
- No live Docker, SteamCMD, Oxide download or GitHub publication integration testing.

## Validation

- Reviewed `RustServer.Web/AGENTS.md`, current `RustServer.Control/openapi.json` and `RustServer.Control/docs/api-contract.md`, the approved Platform Update Management UI specification and both `workspace-v1` Manual Update/Release Apply prototypes.
- Added focused component and integration tests for real percentage display, indeterminate Start/Stop activity, logs, Minimize/Expand, tab switching during Manual/Release Apply/Start/Stop, successful/failed operation outcomes, missing durable operation IDs, reload restoration, cross-tab mutation guards and obsolete stage error clearing on Discard.
- [GitHub Actions run 41932762808](https://github.com/sysdba925/RustServer.Web/actions/runs/41932762808) passed for final Web commit `69651753` on Node.js 22: `npm ci` and the existing `npm run check` (lint, TypeScript, Vitest, production build). **50 test files; 393/393 tests passed; 0 lint errors, 9 non-blocking warnings; production build passed.**
- The full check ran in GitHub Actions; no separate local npm installation or live integration run was performed.

## Decisions

- Share a minimal normalized UI presentation object and active-mutation flag; leave the Manual Update polling in `ManualUpdatePanel` and Release Apply polling in `UpdateManagementPage`.
- Display numerical progress only when Control publishes Manual Update percentage. A running server lifecycle POST or Release Apply task without a published percentage stays indeterminate.
- Distinguish confirmed completion, backend failure and ambiguous response outcome, never treating unknown status as success.

## Commits

- Web overlay implementation and tests: [`da3bbb37`](https://github.com/sysdba925/RustServer.Web/commit/da3bbb379b97d767944dd4d869dd98900d5891f9).
- Discard result persistence and terminal-operation tests: [`62061825`](https://github.com/sysdba925/RustServer.Web/commit/620618250d9ff943d1ab7b1049c419c6f212fec4).
- Final Web HEAD and ambiguous-outcome indicator: [`69651753`](https://github.com/sysdba925/RustServer.Web/commit/6965175392d486af62b9f78133316247e449520c).
