# Iteration 140 — Server configuration, runtime, and operations pages

## Goal

Split the existing RustServer.Web Server screen into three operator-focused subpages while preserving the existing Control and Versions API behavior, state handling, and visual language.

## Added and updated

- Add nested Server routes for `/dashboard/server/configuration`, `/dashboard/server/runtime`, and `/dashboard/server/operations`; redirect `/dashboard/server` to Runtime.
- Align the expandable Server sidebar navigation with the existing Plugins pattern.
- Move existing configuration form, desired/effective values, validation, and save feedback into Configuration.
- Present runtime state, readiness, startup session/milestones, and read-only installed/running/available Rust/Oxide versions in Runtime.
- Group lifecycle commands, Network Access, Rust/Oxide installation and updates, and Operation Activity in Operations.
- Extract readiness indicators from the lifecycle command bar and give the shared SoftwarePanel a read-only mode.
- Update frontend navigation, page-level tests, SoftwarePanel read-only coverage, and Server Storybook stories.

## Current capability

In the RustServer.Web feature branch, operators can navigate between Configuration, Runtime and Operations while sharing the same ControlPlaneProvider state, polling, and mutation safeguards. Existing Server-related backend requests and DTOs remain unchanged.

## Deliberately deferred

- Permissions integration with RustServer.Auth.
- Server Logs.
- Backend API changes, new polling contracts, or a new deployable frontend.

## Validation

- Read the current RustServer.Web routes, layout, components, tests and AGENTS.md before implementation.
- Reviewed the GitHub pull-request file list and the resulting page/router/component sources.
- Added or adapted tests but did **not** execute `npm run check`, typecheck, unit tests, production build, or visual/browser regression in this connector-only session. They remain required before merge.
- RustServer.Web change is proposed in PR #11 (Draft): https://github.com/sysdba925/RustServer.Web/pull/11

## Decisions

- Keep ControlPlaneProvider above the nested Server routes so the source-of-truth state and ongoing operation polling survive navigation.
- Keep all update and lifecycle controls in Operations; Runtime displays authoritative state and version information without mutating actions.
- Reuse existing panels and API clients rather than implementing new backend capabilities.
