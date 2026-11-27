# Iteration 173 — Manual Update V5 UX corrections

## Goal

Restore the approved Manual Update Prototype V5 layout and explicit, durable stage progression while preserving existing Control operations, Release Apply, manual polling and backend-authoritative safety checks.

## Added and updated

- Removed the floating `OperationOverlay`, its Minimize / Expand controls, duplicate operation presentation and dedicated component/tests. Manual Update no longer overlays Discard or other controls.
- Rebuilt the Manual Update workspace beneath the five-stage navigation as two equal-width columns: **selected stage + Discard preparation/confirmation** on the left, and **operation state/progress + logs/errors/details** on the right. Columns stack vertically on narrow screens. Long logs and the Oxide version list scroll.
- Kept a single progress control for the currently monitored Manual operation; percentage is shown only when Control reports one. Operation ID, status, step, description and logs are read from existing operation responses. Monitoring remains focused on the active operation even when the operator inspects another stage; a newly accepted operation ID takes precedence over stale history.
- Fixed `manualStageIndicator` and `canRunManualStage` to derive the next stage from **ordered persisted `completedStages`** rather than requiring `currentStage` to equal the next stage. The Control-compatible state `{status: "WaitingForOperator", currentStage: "Source", completedStages: ["Source"]}` now displays Source **Completed** and Update Rust **Next**, enables Update Rust only after operator selection and never submits SteamCMD automatically.
- Preserved Failed/Interrupted operation guards, backend prerequisites for all five commands, operator-driven navigation, Discard confirmation and `409` handling, operation restoration, read-only tab navigation, and cross-tab mutating-operation protection.
- Removed all Manual Update Server testing controls, Start/Stop/Refresh status UI, lifecycle request handling and related presentation state. Existing **read-only `GET /api/server/status` preflight checks** remain for Apply Rust and Apply Oxide. Server lifecycle remains outside Update Management.
- Corrected React StrictMode initial workflow restoration: an initial hidden-panel read is considered completed only **after a successful authoritative snapshot**, not when its effect starts. A StrictMode-aborted read therefore cannot suppress the succeeding read; hiding an already loaded tab does not cause a redundant refresh.
- Updated only `docs/ui/prototypes/server-release-management/manual-update/prototype-v5.html` in Platform to show the explicitly requested two-column monitoring and Discard layout, eliminate the obsolete Server testing section, and put demo progress into a single right-side display. Retained V5 stage navigation, colors and visual storyboard without adding backend requests.

## Current capability

Manual Update has five operator-selected stages with green completed and orange next-stage indicators derived from Control's persisted completedStages, and preserves its real operation polling. Stage actions, options, Oxide selection, publish confirmation and Discard remain accessible in the left column. A separate right column displays the authoritative active or selected-stage operation and its real progress, logs and failures. The shared Update Management header and Release Apply flow remain in place.

## Deliberately deferred

- No additional operation polling, backend workflow engine, cancellation, automatic retry, rollback, automatic navigation, or server lifecycle controls were introduced.
- No changes to RustServer.Control and no live SteamCMD, Docker, GitHub Release or game-server integration testing.
- Prototype V5 remains a **static visual storyboard** using example data and demo transitions. Its historical `keepCurrent` demonstration automatically marks Apply Rust complete, while production Web intentionally still requires the explicit Apply Rust step mandated by Control; the demo-only divergence was not changed outside the operator's requested corrections.
- V5 sample screens and production API-connected screens are not pixel-identical: the Web Oxide table includes availability/prerelease fields from Control, and real operation status replaces storyboard simulations.

## Validation

- Reviewed `RustServer.Web/AGENTS.md`, the primary Platform `manual-update/prototype-v5.html`, current `RustServer.Control/openapi.json` and `RustServer.Control/docs/api-contract.md`, current Manual Update implementation and tests; `workspace-v1` remained a shell/style reference only.
- Added mandatory Source-to-Update Rust UI regression for `currentStage = Source` and `completedStages = ["Source"]`, checked all five stages in sequence with persisted metadata and Failed/Interrupted guards, and verified no implicit SteamCMD action.
- Focused tests cover equal-width column structure, accessible Discard confirmation, absence of the floating overlay and Start/Stop controls/requests, single backend-driven progress indicator, logs and operation details in the right column, operation restoration, StrictMode initial loading and cross-tab protection.
- [Final Web GitHub Actions run 41938399660](https://github.com/sysdba925/RustServer.Web/actions/runs/41938399660) **passed** on Node.js 22: `npm ci`, then `npm run check` (lint, TypeScript, Vitest, production build). **49/49 test files, 387/387 tests passed**; lint 0 errors / 7 warnings; build passed.
- Checks ran in GitHub Actions; no separate local `npm run check` or live integration session was performed.

## Decisions

- Control remains the source of truth. `currentStage` may identify a just-completed stage; UI readiness derives from ordered completedStages plus persisted status and required result metadata.
- The left stage and right operation monitor replace the duplicate global overlay. The existing Manual Update and Release Apply operation polling is untouched; only the minimal cross-tab busy signal is shared.
- Prototype V5 governs Manual Update content and styling; `workspace-v1` continues governing only the common shell and tabs.

## Commits

- Web layout, progression, overlay removal and regressions: [`957c65a3`](https://github.com/sysdba925/RustServer.Web/commit/957c65a3ca52ea9c52011ee81755b0d439c4a737).
- Web JSX correction: [`3cc49856`](https://github.com/sysdba925/RustServer.Web/commit/3cc49856dca70b28c932560470ebd687e664f4e3).
- Web StrictMode and V5 nav refinement: [`ab2b67b2`](https://github.com/sysdba925/RustServer.Web/commit/ab2b67b2ecfe77b640c1254d007a309cb89ffef9).
- Final Web HEAD: [`f2f02b71`](https://github.com/sysdba925/RustServer.Web/commit/f2f02b71d30f2d070cfad57cdfbe6305a827c1ec).
- Platform Prototype V5 update: [`4952ff80`](https://github.com/sysdba925/rust-server-platform/commit/4952ff80badf69ca9e626613cb44003409e64b6a).
