# Iteration 150 — Existing Runtime C# plugin upload MVP

## Goal

Let an operator select a matching .cs file in Installed Plugins and replace one existing, managed Runtime script in Staging + Development, without bypassing the separate Runtime Diff and Git Commit + Push workflow.

## Added and updated

- RustServer.Plugins adds a guarded multipart POST `/api/runtime/plugins/upload-script` for existing .cs files (2 MiB limit).
- Upload validates exact script filename, physical Enabled/Disabled placement, Staging + Development Baseline, tracked/unignored Git identity, and absence of pending Runtime modifications before replacing bytes.
- A persistent operation report records the write; neither Git HEAD nor Baseline is changed. No automatic RCON reload, Rust lifecycle control or deployment.
- RustServer.Web enables matching .cs file selection and upload from Installed Plugins; it shows errors or a success instruction to review Runtime Diff and commit explicitly.
- Nginx `/plugins-api/` location permits up to 3 MiB request bodies (multipart overhead included), retaining existing Admin auth.

## Current capability

Changes are in feature branches/PRs only; nothing is merged or deployed. Backend `openapi.json` requires regeneration with the official contract generator before merging. .NET and Node toolchains and Windows publish are not available in this GitHub editing session.

## Deliberately deferred

- ZIP/multifile package routing, mapping confirmation, plugin creation, diff preview before mutation, bundled install and automatic Commit + Push/Apply remain part of the future UC-13 package updater.
- Direct upload is intentionally rejected if Runtime already differs from its applied Git Baseline.

## Validation

- Reviewed `RustServer.Plugins` requirements, domain model, operations, UC-13, architecture, API contract, runtime adapters and existing API tests, plus Web Installed UI and platform Nginx configuration.
- Added negative API tests and Web upload tests in feature branches; actual builds/tests are pending.
- Required before merge: regenerate `openapi.json`, run backend contract generator `--verify`, run `dotnet test` and `npm run check`, and check Nginx configuration in Bootstrap staging.

## Decisions

- Start with **one target existing .cs**, not a general purpose package updater.
- Keep Runtime, Git workspaces, and Baseline distinct; no implicit Git commit or Oxide reload.
