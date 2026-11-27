# Iteration 161 — PrepareRust SteamCMD Linux workspace access and operation logs

## Context

The existing PrepareRust worker in `RustServer.Control` could restore a verified Rust archive while running under the `rustserver` service's `UMask=0027`, leaving its contents insufficiently writable by the SteamCMD container's different UID. SteamCMD stdout/stderr returned by `SystemProcessExecutor` were not persisted in Manual Update operation logs.

## Changes

- Control commit [`9b598514`](https://github.com/sysdba925/RustServer.Control/commit/9b598514c16bac72e8f71e170b779b3b8fd1578b) adjusts only the operation-specific `<WorkspaceRoot>/<operationId>/rust` directory before the SteamCMD process runs.
- Reuses the existing staging permission conventions: reject symbolic links, grant group read/write and directory traversal, and set setgid on directories so SteamCMD-created entries inherit the `rustserver` group. Retains existing file execute bits. On Linux, `setfacl` grants the SteamCMD image's UID 1000 `rwX` on that private workspace only; no recursive world-writable mode, Runtime permission modification, or privileged container is used.
- Uses the current `IProcessExecutor` and `ManualUpdateOrchestrator.AppendLogAsync` to persist bounded SteamCMD stdout/stderr lines, deduplicate messages, omit common credential-bearing lines and record failures before reporting a nonzero exit code.
- Preserves the existing state machine, Context, Command Handlers, queue, orchestration, ZIP integrity and symlink checks, ApplyRust boundary, Oxide and GitHub behavior. No API schema or contract change.
- Extended the existing focused PrepareRust tests for the scoped Unix permissions and the successful/failed SteamCMD operation logs.

## Validation

- CI: [run 41887463364](https://github.com/sysdba925/RustServer.Control/actions/runs/41887463364).
- Linux Release solution build: **passed**.
- Linux x64 Launcher build: **passed**.
- Focused PrepareRust tests: **3 passed**, including the new permissions/log assertions (process execution was mocked).
- OpenAPI contract generator `--verify`: **passed**, run independently of the full suite.
- Full Linux test suite: **298 passed, 8 failed (306 total)**. Remaining failures occur in previously failing CheckSource HTTP/integration tests and the obsolete `/source/check` stub expectation; they were not removed, suppressed or investigated.
- Windows CI job was cancelled by the workflow's fail-fast behavior before it completed its build.

## Docker verification limitation

An actual Docker Compose smoke test with the real SteamCMD image was **not executed**. The available Linux execution environment has neither the `docker` executable nor a Docker socket and is not connected to the user's production Linux server. Mocked `IProcessExecutor` tests do not establish container filesystem access.

## Remaining operational risks

- Confirm on the target Linux host that `setfacl` (the `acl` package) exists and that the SteamCMD image's effective UID is 1000. A failed ACL grant stops PrepareRust instead of falling back to unsafe global permissions.
- Before treating the operation as production-verified, perform the requested real Compose smoke test on an operation-style Workspace and confirm read/create/modify/delete access by the container, plus post-execution access by `rustserver`. This smoke test must not download the full Rust Dedicated Server.
