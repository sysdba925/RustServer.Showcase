# Rust privileged permissions reconciliation

Issue: https://github.com/sysdba925/RustServer.Control/issues/1

## Boundaries

Auth is the sole source of truth for the set of privileged Identity users. Control never reads Auth's SQLite. Auth availability affects only permissions; the shared topology is required at process startup.

- Control calls Auth: `GET /api/internal/server-permissions` without authentication headers.
- Control preview: `GET /api/server/permissions`, a read-only, fresh reconciliation.
- Control apply: `POST /api/server/permissions/apply`, JSON `{"previewVersion":"v1:..."}`.
- Roles are exact in Auth (`Admin`/`Moderator`), normalized to `owner`/`moderator` for Rust.
- An absent, malformed, or duplicate linked SteamID64, any malformed privileged Rust line, or a desired roster without an Admin blocks Apply.
- Rust-only owners and moderators are proposed removals ONLY after Auth has supplied a complete valid privileged roster.
- GET creates no session state; POST re-reads both sources under `IServerMutationLock`, compares the version, and rejects stale previews (HTTP 409, code `permissionsPreviewStale`).
- If Rust is stopped, only `server/<identity>/cfg/users.cfg` is updated atomically; unrelated lines and comments are preserved.
- If Rust is running and ready, only validated SteamID64 values are sent via `IRconClient` using Rust privilege commands and `server.writecfg`. Control does not rewrite live users.cfg. Persisted roles are re-read for verification; ambiguous partial failures produce a 502 instead of pretending rollback succeeded.
- Existing asynchronous server mutations block Apply. A second concurrent Apply is serialized by the shared lock and must recheck its preview version.

## Operator configuration

Control requires `RUSTSERVER_AUTH_URL` from `/etc/rustserver/topology.env`.
Auth and platform Nginx consume the same HTTP loopback URL with an explicit port.
There is no fallback. Remove legacy `ServerPermissions__AuthBaseUrl` settings;
update the shared topology before deploying, then restart Auth and Control.

No shared secret or cookie is required for the internal roster request.
Auth retains its loopback listener; the internal route must not be publicly proxied.

The Control process must also have read/write access to `RustServerControl__RustServerDataPath/server/<RustServerControl__RustServerIdentity>/cfg/users.cfg`. The directory must be on the same filesystem as the temporary file for atomic rename. Enforce a restricted service-account ownership/mode in host provisioning. Symlinked path segments and invalid identities are rejected by Control.

## Operational recovery

A 409 `permissionsBlocked` means correct the Auth roster or malformed Rust configuration before retrying. A 409 `permissionsPreviewStale` means Refresh, examine the new diff, then Apply again. A 502 `permissionsRconPartialFailure` is **not** evidence of rollback: inspect the live Rust privileges and persisted `users.cfg`, then refresh the preview. Users may need to reconnect for changed Rust privileges to take effect. Do not force a second command sequence without re-reading the state.
