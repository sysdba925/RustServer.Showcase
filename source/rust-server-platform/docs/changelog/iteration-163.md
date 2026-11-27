# Iteration 163 — Manual Update ApplyRust execution

## Context

Manual Update already persisted CheckSource and PrepareRust results, including a verified Rust Workspace, clean Rust Draft ZIP and Rust Build ID, but ApplyRust was not executable. This iteration implements only ApplyRust, without expanding the workflow architecture.

## Changes

- Implemented ApplyRust in [RustServer.Control commit `0545aa69`](https://github.com/sysdba925/RustServer.Control/commit/0545aa69d52a4e91d7a3ee503042033b0da75430) on `develop`, via the existing Command Handler, ManualUpdateOrchestrator, State, durable operation tracking and the same background dispatch convention as the other implemented Manual Update commands.
- Validates the completed PrepareRust operation, its expected operation-specific Workspace/Draft locations, the Draft ZIP SHA-256 and size, the Workspace contents against the Draft entries, and symlink/path safety before touching Runtime.
- Under the existing server mutation lock, checks that Rust is stopped, then invokes the existing `RustRuntimeApplier`. This preserves Runtime-owned `server`, `cfg`, `oxide` and unrelated directories according to Release Apply rules and does not duplicate file-copying logic.
- Reuses `ReleaseInstallationVerifier` file-by-file SHA-256 comparison to verify that Runtime's Rust files exactly match the prepared Workspace. A matching prepared Rust Build ID is recorded in the durable operation result; successful completion advances the State to Oxide without invoking the next command.
- Failures before Runtime writes do not require reconciliation. Once Runtime mutation begins, failures require explicit reconciliation to avoid blindly repeating partial changes. Operation progress, logs and error/result fields remain in the existing durable store.
- The `POST /api/releases/management/rust/apply` endpoint advertises 202 Accepted, 409 Conflict and 503 Service Unavailable instead of the old 501 stub. The committed generated `openapi.json` and `docs/api-contract.md` artifacts have been updated and verified.
- Added two essential tests: successful Rust application with preserved user data/configuration/plugins and workflow transition; and an early safety failure when the Rust server is running. Removed only the obsolete 501 assertion for the implemented route.

## Verification

- [GitHub Actions run 41896698796](https://github.com/sysdba925/RustServer.Control/actions/runs/41896698796):
  - Linux Release solution build and Linux x64 Launcher build: **passed**.
  - Focused ApplyRust tests: **2 passed**.
  - Focused PrepareRust tests: **3 passed**.
  - Complete Linux suite: **299 passed, 0 failed**.
  - Generated OpenAPI `--verify`: **passed** independently of tests.
- The existing Release Apply application/verification mechanisms were reused; no integration test against a live Rust Docker server was performed.

## Limitations and deployment impact

- Build verification is provenance-based: the Draft matches the Workspace and the installed Rust files match that Workspace byte-for-byte. The existing infrastructure does not independently extract a build ID from the stopped Runtime binary; the recorded Build ID is the verified PrepareRust build identity, **not** a second independent Build ID measurement.
- No new configuration, frameworks, database schema, workflow engine, SteamCMD execution, Rust Draft generation, automatic server startup, Oxide application or GitHub publication.
- As with Release Apply, failure after starting Runtime writes may leave partial Rust changes and requires explicit operator reconciliation.
