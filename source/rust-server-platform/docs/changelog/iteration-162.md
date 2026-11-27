# Iteration 162 — CheckSource focused coverage and Linux workflow file lock

## Context

The Manual Update CheckSource API integration tests had overlapping error-case coverage, while their shared polling surfaced intermittent HTTP 503 on Linux when the worker persisted progress concurrently. The underlying durable workflow lock treated the Windows sharing-violation codes as retryable but not Linux's EAGAIN (11).

## Changed

- \`RustServer.Control\` commit [\`b3cf625d\`](https://github.com/sysdba925/RustServer.Control/commit/b3cf625dba3692e3343350ace9dc90a9a312be44) retains exactly three integration scenarios in \`CheckSourceExecutionTests.cs\`: verified source with durable result and no Runtime mutation; malformed ZIP with valid published checksum; and concurrent CheckSource / Release Apply reservation conflict.
- Removed duplicate individual failure scenarios for absent source/archive, GitHub or manifest errors, plus a separate corrupt-installation-record case. The three retained tests continue to exercise the real API and durable state. No new test classes or coverage were added.
- Removed the obsolete 501 expectation for the already-implemented \`POST /api/releases/management/source/check\` route from the generic stub test.
- \`FileManualUpdateWorkflowStore.LockAsync\` now retries Unix EAGAIN/EWOULDBLOCK lock contention (Linux 11, macOS 35), while retaining Windows sharing-violation handling and propagating other I/O failures. The OS-level file lock, persistence format, orchestration and HTTP API are unchanged.

## Validation

- [GitHub Actions run 41890442505](https://github.com/sysdba925/RustServer.Control/actions/runs/41890442505): Linux Release solution and Linux x64 Launcher builds succeeded.
- Focused PrepareRust tests: 3 passed.
- Complete Linux test suite: **298 passed, 0 failed, 298 total**; all three retained CheckSource scenarios passed.
- Generated OpenAPI artifacts: \`--verify\` passed without contract changes.
- Windows solution Release build passed.

## Deployment impact

No new configuration, dependencies, workflow schema or public HTTP changes. Temporary Linux file lock contention is retried instead of leaking a 503 to clients; genuine I/O errors remain visible.
