# Iteration 154 — Preserve RustDedicated execution after Release Apply

## Goal

Ensure Rust Dedicated can start after a release archive is applied on Unix.

## Changed

- RustServer.Control adds execute bits to the copied runtime `RustDedicated`
  using .NET Unix file-mode APIs, preserving the other mode bits. Other files
  and Windows behavior are unchanged.
- Added a regression test for first and repeated application, including the
  permissions of another file.

## Validation

- Windows solution build passed; the full test suite passed on rerun (230 tests).
  The first run failed a NetworkAccess API test unrelated to this change.
- Linux container: all five ReleaseRuntimeApplier tests passed.
- API contract verification reported existing stale `openapi.json` and
  `docs/api-contract.md`; the same result was reproduced from the clean parent
  commit in a separate Linux container. No API contract was changed here.
