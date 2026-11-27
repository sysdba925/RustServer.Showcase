# Iteration 141 — Auth address from shared topology

## Goal

Use one explicit Auth URL across Auth, Control and platform deployment.

## Added and updated

- Require RUSTSERVER_AUTH_URL with no runtime fallback in Auth and Control.
- Remove release, launch profile and systemd listener defaults.
- Render Nginx and initial Updater readiness settings from topology; reject
  existing readiness mismatches without silently overwriting operator settings.
- Add Auth/Control agent rules, configurable-port tests and migration instructions.

## Current capability

The three companion branches implement coordinated topology configuration.
Existing installations require the documented explicit migration and restarts.

## Deliberately deferred

- Dynamic Updater registry reload from topology; port changes require explicit
  Auth readiness registry update and Updater applications refresh.

## Validation

- Validation results are recorded in the companion PRs.
- Local .NET SDK is unavailable; build, tests and contract verification run in CI.

## Decisions

- Platform owns initial values. Services reject missing or invalid topology.
- Preserve installed configuration, units, credentials and database state.
