# Iteration 164 — On-demand Oxide Versions API

## Scope

Implemented only `GET /api/releases/management/oxide/versions` in `RustServer.Control` (commit [`2d46f704`](https://github.com/sysdba925/RustServer.Control/commit/2d46f704d322e2ae5ca521c25f649e81c06a6f5d)).

## Changes

- The existing `OxideUpdate` configuration now provides `ReleasesApiUrl`, `LinuxAssetName`, `MaxVersions` and `RequestTimeoutSeconds` defaults, retaining `OxideComposePath`. A dedicated method validates required versions settings on request.
- An on-demand, DI-registered HTTP service reads the configured official Oxide GitHub Releases API with the configured per-page limit and timeout; no cache, worker, durable store, workflow transition or Oxide installation is involved.
- Results expose the official numeric release ID, tag, name, original release notes, publication date, release page, prerelease flag, configured Linux archive name, asset download URL/size/SHA-256 digest when supplied by GitHub, and Linux archive availability. Missing Linux assets are represented as unavailable, not as a successful download.
- Explicit Rust client/game versions may be extracted from this release's own notes (including official patch text such as `Rust update (2635.289.1)`) or release name. This is not a Steam Build ID or an Oxide tag. When no trustworthy version is present, `supportedClientVersion` is null and `compatibilityStatus` is `Unknown`. A found version is marked `Declared`, not automatically `Compatible`, because the selected Runtime's client version is not independently established.
- Failures of the upstream API/invalid JSON are reported as HTTP 502, invalid configuration as HTTP 503, and upstream timeout as HTTP 504. Successful responses are ordered by published time descending.
- Updated the generated OpenAPI and API contract documentation; removed the previous 501 stub expectation. Added two API tests using fake HTTP responses for successful mapping and unavailable/unknown metadata.

## Verification and limitations

- Linux and Windows Release builds and Linux full test suite are executed in the repository's GitHub Actions workflow; tests use fake HTTP, not live GitHub calls.
- Real Oxide release notes do not consistently declare a Rust client version. No cross-release inference or date-based guess is made.
- GitHub archive asset `digest` may be absent, in which case `linuxArchiveChecksum` is null.
- No ApplyOxide, PublishRelease, or State/Orchestrator changes.
