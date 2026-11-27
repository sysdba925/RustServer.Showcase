# Iteration 152 — Clickable single-service release publisher

## Goal

Replace the default operator console menu with a mouse-driven Windows PowerShell GUI and a live, persistent build log.

## Changes

- Added `deploy/operator/publish-services-gui.ps1` using Windows Forms and Windows PowerShell 5.1.
- The default `publish-services.ps1` entry point now opens the GUI when called without CLI service selection; existing `-Services` automation remains unchanged.
- Double-clicking adjacent `publish-services.cmd` starts a hidden-console GUI rather than requiring menu key presses and a typed YES.
- The GUI chooses exactly one of nine services and directly runs Dry Run, Development or Production via the existing per-service PublishProfiles / Web publisher.
- Both stdout and stderr are tailed while the process runs, and the full combined diagnostic text is saved per invocation under `%LOCALAPPDATA%\RustServer\publisher-logs`.
- The UI stays open after an error, reports nonzero exit codes, and provides a button to open the saved log.
- Production confirmation, source control checks, versioning, artifacts and release retention remain owned by the service publishers; no second release implementation was introduced.

## Safety

- No actual service was published, no GitHub release created or deleted, and no VM/VPS was accessed.
- Changed only the local operator UI and its integration with existing publisher entry points.
- One service per GUI run; publishing controls are disabled while a run is active.

## Verification

- Added `deploy/operator/tests/publish-services-gui-tests.ps1` for syntax, entry-point routing and command-contract assertions without invoking a real build.
- Reviewed the original publishers and PublishProfiles. Windows PowerShell/WinForms is unavailable in this environment, so the GUI and its tests still require Windows execution.

---

# Iteration 152 — Opaque ZIP uploads for installed plugins

## Goal

Restore the planned ZIP upload option in Installed Plugins without unpacking, applying or deploying archive contents on the Rust server.

## Added

- RustServer.Plugins: `POST /api/runtime/plugins/upload-archive` accepts a ZIP for an existing Staging + Development plugin, validates the ZIP directory without extraction and atomically stores intact bytes under `PluginManagement:StateRootPath/uploaded-archives/<script>.zip`. Re-upload replaces the archive.
- RustServer.Web: upload dialog accepts either the exact matching `.cs` script (existing Runtime replacement flow) or a `.zip` with independent archive-upload API. The confirmation explicitly distinguishes archive storage from actual Runtime update.
- Bootstrap/Nginx: raise authenticated `/plugins-api/` body cap to `22m` to allow bounded 20 MiB ZIP files.
- Documentation/tests: new API contract, operation history type, ZIP invalid/missing Baseline and saved-bytes tests, Web selection/client tests.

## Limitations and safety

ZIP upload does not unpack on the Rust host, update `oxide/plugins`, write to either Git repository, affect Baseline, or automatically commit, deploy or reload plugins. Packages stored in plugin service state do **not** appear in Runtime Diff; the full UC-13 package mapper is still a future feature. Existing `.cs` upload remains separate.

## Current status and validation blockers

Platform PR #20 is approved for merge, retaining the existing 22m Nginx request limit for uploads up to 20 MiB plus multipart overhead. This merge does not deploy services or confirm the companion backend/Web releases. C# OpenAPI artifact `openapi.json` must be regenerated with the official .NET contract generator and verified, backend and Web tests run, and Nginx validated in a staging Bootstrap environment. GitHub-only connector cannot execute these toolchains.

## Deployment impact

Nginx limit changes require platform Bootstrap/reprovision of its managed configuration. No new env var or service path configuration is introduced; archive storage uses the existing persistent Plugins state root.
