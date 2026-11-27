# Iteration 166 — Manual Update ApplyOxide

## Scope

Implemented `POST /api/releases/management/oxide/apply` in `RustServer.Control/develop`, latest commit [`6e30e630`](https://github.com/sysdba925/RustServer.Control/commit/6e30e630a9ad97ed756d580b456ba8ba2f1614b0). The operator submits the exact `oxideVersionId` tag returned by the existing Oxide Versions API.

## Implementation

- Registered an `ApplyOxideExecutionQueue` and `ApplyOxideExecutionWorker` through the existing Manual Update execution port, Command Handler, Orchestrator, durable store and operation progress contracts. The endpoint now submits a tracked operation with `202 Accepted`, or `409 Conflict` when workflow prerequisites or shared mutation reservations prevent submission.
- The worker resolves the exact selected tag against fresh metadata retrieved from the **configured** GitHub Releases catalog. It uses only the Linux asset download URL supplied by that verified release metadata, never a client-supplied URL.
- The `OxideUpdate` section now includes `DownloadTimeoutSeconds: 180`, separate from existing `RequestTimeoutSeconds: 15` used for release metadata. Both timeouts are taken from configuration. Asset responses must be successful HTTPS downloads.
- Downloads the original `Oxide.Rust-linux.zip` as a temporary operation-specific file; compares byte count against GitHub's published asset size and SHA-256 against GitHub's published digest if supplied. Independently computes the SHA-256 and retains the unchanged original bytes at `CacheRoot/manual-update-drafts/<operationId>/oxide.zip`.
- Reuses `FileReleaseWorkspace` archive verification and ZIP safety checks for extraction into a fresh per-operation `oxide` workspace. Reuses `OxideRuntimeApplier.ValidatePayload` for payload prevalidation.
- Checks the server is stopped under the existing server mutation lock, then uses `IOxideRuntimeApplier` to overlay only allowed Oxide files without changing plugins, configuration or player saves. Reuses SHA-256 file comparison from `ReleaseInstallationVerifier` to verify the installed Oxide files, and re-verifies the retained Draft's bytes.
- Persists the selected version, Draft reference, SHA-256 and size in the operation result. Successful completion advances the durable Manual Update workflow to `CreateRelease`; no PublishRelease command or automatic startup is executed.
- Failures before Runtime writes are recorded without requiring reconciliation. Failures after attempting Runtime mutation require reconciliation; there is no rollback or automatic retry.
- Updated the generated `openapi.json` and `docs/api-contract.md` response contract (400/202/409/503) and removed only the obsolete `501` stub assertion.

## Tests and CI

- Added exactly two focused ApplyOxide tests using a fake HTTP source and isolated temporary directories: successful application preserving user files and exact clean-archive retention; and stopped-server safety where an already running server prevents Runtime mutation.
- [GitHub Actions run 41907991553](https://github.com/sysdba925/RustServer.Control/actions/runs/41907991553): Linux Release solution build, Linux x64 Launcher build, focused ApplyOxide (2/2), focused PrepareRust (3/3), focused ApplyRust (2/2), complete Linux suite **302 passed, 0 failed**, and generated OpenAPI `--verify` all passed. Windows Release build passed.

## Limitations

- The selected tag is resolved from the configured, fresh **latest `MaxVersions` releases** list. If a previously displayed tag has fallen outside that list, the operation fails safely and does not install it.
- A GitHub release asset digest is optional; when missing, the download is still checked against the published byte count and the computed SHA-256 is recorded and used to verify the retained Draft.
- Tests use fake HTTP and temporary file trees. Live GitHub downloads and a real Docker-backed Rust server were not exercised in this CI run.
- No Rust preparation changes, Rust Draft rebuilding, automatic server start, PublishRelease implementation or Web UI changes.
