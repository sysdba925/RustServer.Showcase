# Iteration 179 — Dynamic Runtime Diff demo

## Goal

Make Runtime Diff content and selection workflows testable in the existing Plugins Deployment demo.

## Added and updated

- Generate random managed Runtime file additions, deletions and modifications against the current applied Baseline, including text comparisons for Plugins and Configs.
- Keep content, source preview, operations and the affected Installed plugin entries aligned with the generated snapshot.

## Current capability

The Runtime Diff refresh displays a new snapshot, which can be empty. File content remains stable until another diff request or a Runtime operation changes the snapshot.

## Deliberately deferred

- The demo has no persistent storage or real Runtime or Git changes.
- The UI uses the same GET request for initial loading, Refresh and post-operation reloads, so each of these requests generates a new snapshot.

## Validation

- The complete Web test suite passed: 50 files and 396 tests, including mock model and HTTP handler coverage.
- Type checking, lint and the demo build passed; lint reported existing warnings and the build reported a chunk-size warning.

## Decisions

- Keep generation within the existing mock deployment state and handlers; the real backend and API contracts remain unchanged.
