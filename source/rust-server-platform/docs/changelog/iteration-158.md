# Iteration 158 — Manual Update CheckSource execution

## Context

The five Manual Update commands had durable workflow transitions and shared operation coordination, but no concrete executor. CheckSource was still HTTP 501 and did not inspect the applied Release or the clean Rust source archive.

## Changed

- `RustServer.Control` implementation commit [`164bf114`](https://github.com/sysdba925/RustServer.Control/commit/164bf1143ed38789c5384b566204ce2c08e82cc4) connects only `CheckSource` to a durable-ID dispatch queue and hosted worker through `IManualUpdateExecutionPort`. The existing Command Handler, orchestrator, state machines, durable workflow store and shared operation reservation remain authoritative.
- The source inspector reads Release Apply's `installed-release.json` rather than constructing a source from Runtime or selecting a Release. It validates installation record identity, positive numeric Rust Build ID, Rust/Oxide archive metadata, and matching published GitHub Release manifest.
- Clean Rust archive verification reuses Release Apply's GitHub storage, credentials, cache, size and SHA-256 implementation; it independently opens and reads the ZIP, rejects unsafe entries, and requires usable content. Both local cached and freshly downloaded bytes must pass verification. Oxide archives are not fetched by CheckSource.
- Successful execution persists steps `ValidatingAppliedRelease` and `CheckingCleanArchive`, progress, logs, the verified archive reference, and a typed `CheckSourceResult`. Failed checks retain history and produce structured errors; restart recovery interrupts unfinished execution without automatic replay.
- `POST /api/releases/management/source/check` now queues with HTTP 202 plus `operationId` and `workflowId`, rejecting shared operation conflicts with HTTP 409. `GET /api/operations/{id}` and `GET /api/releases/management/state` expose the same durable workflow.
- Updated HTTP contract artifacts, contract tests and CheckSource integration tests. GitHub Actions now runs the OpenAPI `--verify` command after the Linux test suite.
- `PrepareRust`, `ApplyRust`, `ApplyOxide`, `PublishRelease`, Web UI, Runtime mutations, SteamCMD, Oxide installation and publication remain untouched.

## Validation

- Automated tests cover the successful path, missing applied Release, missing or corrupt archive, malformed ZIP despite matching SHA-256, corrupted manifest, metadata mismatch, GitHub/network errors, history persistence, concurrent/conflicting operation rejection and unchanged Runtime files. Existing recovery and Release Apply tests remain in the full suite.
- The implementation was committed through the GitHub connector; the local execution environment has no .NET SDK, so local `dotnet build`, `dotnet test` and contract generation could not be run.
- CI build, tests and generated OpenAPI verification: [GitHub Actions run 41862040220](https://github.com/sysdba925/RustServer.Control/actions/runs/41862040220). Refer to the run for its authoritative results.

## Deployment impact

Uses the existing `RUSTSERVER_RELEASE_APPLY_*` configuration, Release Apply installed record and archive cache. No new secret, second operation store or new Runtime path is introduced. CheckSource requires access to the published manifest and to verified local or downloadable clean Rust source data.
