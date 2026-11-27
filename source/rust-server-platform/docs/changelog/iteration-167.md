# Iteration 167 — Manual Update PublishRelease

## Scope

Implemented `POST /api/releases/management/publish` in `RustServer.Control/develop`, final Control HEAD [`ec6503d1`](https://github.com/sysdba925/RustServer.Control/commit/ec6503d112688eb27dbdb53b9d300a22c9ffc172).

## Changes

- Registered the existing `PublishReleaseCommandHandler` with a real durable `PublishReleaseExecutionQueue` and `PublishReleaseExecutionWorker`, following Manual Update's existing worker/Orchestrator pattern. The endpoint returns `202 Accepted` with the operation ID, `409 Conflict` for invalid workflow state or conflicting operations, or `503` on scheduling infrastructure failures.
- Requires completed PrepareRust, ApplyRust and ApplyOxide results with matching Rust Build ID, selected Oxide version, operation identities, Draft paths and SHA-256/size. Reuses `FileReleaseArchiveCache.VerifyAsync` and `ReleaseInstallationVerifier.VerifyFilesAsync` to verify both clean archives and the exact prepared Rust/Oxide files in Runtime. Publication does **not** require a stopped server.
- Generates a GitHub tag containing a sanitized Rust Build ID, sanitized Oxide version and unique Manual Update workflow ID. The GitHub publisher uses the existing Release Apply repository/token/asset configuration and authenticated API conventions. It checks whether that release tag already exists, never overwrites it, creates a new published Release, and uploads the independent configured `rust.zip`, `oxide.zip`, `manifest.json` assets.
- The manifest retains the existing Release Apply-readable `FormatVersion`, `ReleaseId`, Rust `BuildId` and archive metadata, and Oxide `Version` and archive metadata. Additional fields include Steam AppID 258550, the GitHub Release name/tag/identity/published time when provided, and Oxide publication date and declared supported Rust client version when available from the existing configured Oxide Versions API. Missing Rust release date or Oxide metadata is left null; no values are fabricated.
- After publishing, reads back the GitHub Release using the existing `GitHubReleaseRemoteStorage` and verifies that it reconstructs exactly the expected `ReleasePackage`. It reads back and hashes all three assets to ensure their lengths and bytes agree with the retained local Drafts and manifest.
- After remote verification, deletes only the operation-specific Rust and Oxide temporary workspaces (preserving original Drafts, Source cache and published assets). Atomically records the installed published `ReleasePackage` using the existing installed-record format **without changing `ManualUpdateResetEpoch`**, then persists the completed durable Manual Update workflow under the workflow file lock.
- Marks any failure after a possible GitHub Release creation as requiring reconciliation, includes a useful partial-publication warning in durable error/logs, preserves both clean Drafts and does not automatically create another Release on retry. Writing the installed record before committing the completed workflow avoids falsely marking incomplete installs successful after a crash.
- Updated generated OpenAPI and API contract documentation, removed the obsolete PublishRelease `501` assertion, and added exactly two PublishRelease tests using fake GitHub HTTP: successful three-asset publication/compatible manifest/installed record with stable reset epoch; and partial GitHub upload failure preserving drafts and preventing false completion.

## Verification

- [GitHub Actions run 41911413783](https://github.com/sysdba925/RustServer.Control/actions/runs/41911413783): Linux Release build passed, Linux x64 Launcher build passed, focused PrepareRust 3/3, ApplyRust 2/2, ApplyOxide 2/2 and PublishRelease 2/2 passed. Full Linux suite **303/303 passed**. Generated OpenAPI `--verify` passed. Windows Release build passed.
- No actual GitHub publication, external GitHub token permissions, Docker server or end-to-end live publication were exercised. Tests use temporary files and fake GitHub HTTP.

## Recovery considerations

- Two separate durable files—`installed-release.json` and the Manual Update workflow document—cannot be replaced transactionally together; the installed record is written first and the active workflow requires reconciliation if a subsequent persistence error or crash occurs.
- Network uncertainty after attempting GitHub creation can mean the Release exists with zero, some or all assets. The operation requires operator reconciliation rather than blindly posting again.
- Workspaces are removed only after a remotely verified upload, before installed-record completion; failure during the final installed-record write may require restoring the workspaces from the retained verified Drafts during manual reconciliation.
- Release Apply remains unchanged and can consume the resulting manifest and assets. No server start/stop, SteamCMD operation, Draft rebuilding, Web UI changes or automatic rollback were added.
