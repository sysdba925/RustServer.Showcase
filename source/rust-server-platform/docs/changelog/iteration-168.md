# Iteration 168 — Manual Update workspace, Source UI (Part 1)

## Goal

Connect the first Manual Update stage in the existing full-screen RustServer.Web Update Management workspace, preserving the working Release Apply implementation.

## Added and updated

- Added a dedicated Manual Update panel, stage view and styles within `src/features/update-management/` following the approved `workspace-v1/manual-update.html` layout. The five horizontally navigable stages are Source, Update Rust, Apply Rust, Oxide and Create Release.
- Added a typed Control client for the published `GET /api/releases/management/state`, `POST /api/releases/management/source/check` and `GET /api/operations/{id}` endpoints, including durable workflow stage results, operation progress, logs and error details.
- On entry and return to Manual Update, the Web UI reads persisted workflow state, restores stage completion and next-stage highlighting, and resumes polling an active operation identified by durable `operationHistory`. Switching tabs retains the component's selected stage. Only an explicit Check State click submits CheckSource; no automatic next-stage navigation.
- Displayed server-reported Source Release, Rust Build ID, archive reference, operation step/progress/logs and actionable errors. Transient polling failures do not imply backend operation failure; interrupted operations are visually distinguished.
- Preserved existing Release Apply Normal/Advanced, operation polling, Reset and success acknowledgement. No Release Apply execution logic was modified.

## Current capability

The operator can open Manual Update, inspect all five stages, validate the already applied published Release and clean Rust source through Check State, monitor its actual backend operation, and return later to the persisted workflow. Stages after Source show contract-derived saved information but their operation buttons are disabled.

## Deliberately deferred

- PrepareRust/KeepCurrent, ApplyRust, Oxide Versions/ApplyOxide, PublishRelease, Discard, server testing controls and integrated mode-specific cancellation UX.
- Runtime rollback and cancellation of running operations are not available through the existing Manual Update API.
- The checked-in Control OpenAPI describes Release Apply stage/execution as numeric enums, while actual HTTP JSON uses camelCase string values. RustServer.Web's working Release Apply model was deliberately left unchanged; Control contract alignment is a separate task.
- General Installed State details cannot be fabricated from the Manual workflow alone.

## Validation

- Added focused API request, backend-derived stage-presentation and Manual Update panel tests covering explicit Check State, completed/next states, persisted active-operation restoration, progress/logs, tab retention and error acknowledgement.
- Reviewed current Control `openapi.json` and `docs/api-contract.md` and checked that all three Part 1 HTTP paths exist, without introducing unsupported writes.
- **Not executed in this environment:** `npm run typecheck`, `npm run test`, `npm run build`. GitHub repository access was available through the connector, but no local checkout/dependencies were present and direct network cloning was unavailable. These commands must be run in the RustServer.Web development or CI environment before considering the implementation fully validated.

## Decisions

- Keep Manual Update as components of the existing Web feature, with Control as the source of truth for workflow state, completion and operation results. No new frontend workflow engine or application is introduced.
- Keep the operator-selected stage local; do not interpret tab switching, error acknowledgement or leaving the workspace as cancellation or rollback.
- Scope this iteration to Source/CheckSource only. No simulated operations, placeholder results or additional backend endpoints.

## Commits

- Web: [`f9ef86c1`](https://github.com/sysdba925/RustServer.Web/commit/f9ef86c106f640ea97521c91c91f1dbf1830d89d) on `develop`.
