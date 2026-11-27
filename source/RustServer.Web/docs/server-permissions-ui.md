# Server Permissions UI

Implemented on Server → Configuration, below Server Configuration.

## Authoritative contracts

Reviewed Control develop at `6f691850dbe876db7acbef57747150494b157cbf`:
- [openapi.json](https://github.com/sysdba925/RustServer.Control/blob/6f691850dbe876db7acbef57747150494b157cbf/openapi.json)
- [docs/api-contract.md](https://github.com/sysdba925/RustServer.Control/blob/6f691850dbe876db7acbef57747150494b157cbf/docs/api-contract.md)

Both permissions endpoints and all five schemas are now published. The earlier
blocker recorded by PR #12 is resolved. Web calls only Control through the
existing API base URL and never receives Auth's internal key.

The TypeScript DTOs mirror required/optional properties and nullability.
Status, role, and action properties remain strings as published; display
labels are separate frontend mappings. Unknown statuses cannot enable Apply.

## Behavior

ServerPermissionsPanel owns its request and presentation state locally without
duplicating ControlPlaneProvider state. Opening Configuration fetches a fresh
preview. Loading has a spinner and explicit text. The table shows the full
SteamID64, Auth desired role, Rust current role, and action; Rust-only accounts
are identified and missing Steam IDs remain visible as backend issues.

There is one request button: Refresh or Apply Changes. Requests disable it and
a synchronous in-flight guard prevents duplicate mutations. Privileged removals
require confirmation. Apply posts the exact reviewed previewVersion without a
preliminary GET. Success displays the backend counts and triggers a new GET;
only that read can establish In Sync. Failed reads or applies restore Refresh.
Errors and issues appear below the table, above the button. A stale preview
requires Refresh; partial RCON failure explicitly leaves the current state
uncertain. A previous preview remains visibly unverified after errors.

No new navigation, fake last-sync history, startup/wipe auto-apply, backend,
or global state system was added. Storybook uses isolated injected API fixtures,
not production endpoints or a local mock backend.

## Validation and changelog

- npm run check: lint, typecheck, 297 tests, and production build passed.
- npm run build-storybook: passed.
- Browser visual check was attempted but could not run in this environment:
  the available Chromium process exits immediately on launch. Desktop/mobile
  visual verification remains outstanding; no screenshot approval is claimed.
- Existing unrelated lint warnings and the existing large-bundle warning remain.
- Component and HTTP tests cover loading, Refresh/Apply transitions, direct token
  POST, role changes, missing Steam IDs, destructive confirmation, GET/POST errors,
  stale preview, partial failure, follow-up GET, invalid tokens, and cancellation.

Product change: added the Server Permissions review/apply panel and the Control
API client. The platform screen specification reviewed at
docs/ui/screens/server.md still describes Runtime and Startup only; the explicit
task defines this Configuration addition. Platform edits, including its shared
changelog, are excluded by the task. This Web document and the PR record the
change; platform documentation/changelog alignment remains a separate follow-up.

Deployment remains separate: provision matching ServerPermissions__InternalApiKey
in Auth and Control. No secret was added to Web. Live server permissions cannot
be verified here without the deployed services and their configured secret.
