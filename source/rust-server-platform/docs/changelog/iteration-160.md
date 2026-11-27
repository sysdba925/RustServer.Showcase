# Iteration 160 — Manual Update PrepareRust execution

## Context

The durable Manual Update workflow, CheckSource, Command Handlers, Orchestrator and GoF State/Context already existed. PrepareRust was a non-executing API stub. This iteration implements only the next operation, without implementing ApplyRust, Oxide or publication.

## Changed

- Implemented PrepareRust in RustServer.Control commit [7140d214](https://github.com/sysdba925/RustServer.Control/commit/7140d214a43b81976a520d2b42448e70910610f1).
- Registered the PrepareRust execution port, durable-ID queue and worker through the existing ManualUpdateOrchestrator. Recovery does not automatically replay the operation after restart.
- Reused Release Apply's verified Rust ZIP extraction into a private per-operation Workspace, validating the installed Release identity and the source archive's checksum/size again. Runtime remains outside the workspace.
- SteamCMD mode uses the existing Docker Compose service and configured SteamCmdComposePath with RUST_SERVER_PATH set to the prepared Workspace. It reads Rust's Build ID from Steam's appmanifest, removes SteamCMD metadata from the game files and produces a clean ZIP draft.
- KeepCurrent mode uses the already verified Source Build ID without invoking SteamCMD. It still creates a real prepared Workspace and ZIP draft.
- The Rust Draft is stored under the configured cache root and records its durable path, SHA-256 and size. Both modes persist operation steps, progress, logs, result or failure. Only a successful result transitions UpdateRustState to ApplyRustState; no ApplyRust job is started.
- The PrepareRust endpoint now advertises 202 Accepted, 409 Conflict and 503 Service Unavailable, alongside existing 400 validation. Updated the generated OpenAPI and Markdown contract artifacts.
- Added three narrowly scoped PrepareRust execution cases: SteamCMD success, KeepCurrent success, and SteamCMD failure. Existing stub coverage no longer expects 501 for the now-implemented PrepareRust route.
- Updated CI to run the focused PrepareRust tests separately and to verify OpenAPI independently of full-suite failures.

## Validation

- [.NET build and test run 41885299542](https://github.com/sysdba925/RustServer.Control/actions/runs/41885299542): Release solution builds on Linux and Windows succeeded; Linux x64 Launcher build succeeded.
- Focused PrepareRust tests: **3 passed, 0 failed**.
- Generated OpenAPI contract verification using --verify: **passed**, independently of the full test step.
- Full Linux suite: **296 passed, 10 failed, 306 total**. Failures were in existing CheckSource HTTP/integration scenarios and the obsolete /source/check stub expectation. These unrelated failures were not investigated or concealed by removing tests.
- The pre-existing XML documentation compiler warnings (CS1570/CS1587) remain.

## Deployment impact

- Uses the existing Release Apply paths and the existing RustServerUpdate:SteamCmdComposePath configuration; no new external services, database, workflow schema, scheduler or execution framework.
- PrepareRust creates operation-specific files beneath the configured WorkspaceRoot and CacheRoot. It does not modify Runtime, apply Oxide, upload to GitHub Releases or automatically queue ApplyRust.
- ApplyRust execution is explicitly deferred to a separate task.
