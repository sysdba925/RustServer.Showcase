# Iteration 135 — Installed Plugins catalog matching

## Goal

Enrich the RustServer.Web Installed Plugins view with Catalog identity, selected icon, author, and version metadata without coupling the independent backend services.

## Added and updated

- Extend Web Runtime API types with nullable on-disk `installedVersion` from RustServer.Plugins.
- Add the published `POST /api/plugins/resolve` batch ScriptName lookup and the Catalog `scriptName` API types.
- Resolve installed runtime script names to Catalog IDs, then fetch Catalog plugin details to show image, display name, author and `currentKnownVersion`.
- Keep Runtime state, Enable/Disable controls and the existing 502 post-mutation physical-state reconciliation independent from Catalog availability.
- Add Installed/Catalog version columns, a conservative numeric-version update indicator, and an Upload/Change modal accepting a local `.cs` or `.zip` selection, with submission unavailable.
- Extend focused Web tests for batch resolution, matching/fallback, catalog outage and disabled upload.

## Current capability

Operators can inspect installed script versions, follow matched entries into the independent Catalog, compare simple numeric versions and continue toggling physical script states even if Catalog lookups fail. An unmatched Runtime plugin remains visible with its script name and installed version.

## Deliberately deferred

- No plugin package upload, update, commit/deploy or ZIP inspection request because RustServer.Plugins has no published package-upload contract.
- Catalog Resolve currently returns script-name-to-ID only; Web fetches details per matched Catalog ID. No new backend endpoints or backend-to-backend calls.
- No automatic Catalog creation or repair of incorrect ScriptName values.
- No broad compatibility or schema migration for existing PluginCatalog data; current backend Code First baseline remains separately owned.

## Validation

- Examined the published `RustServer.Plugins/openapi.json`, `docs/api-contract.md`, and `RustServer.PluginCatalog/docs/api-contract.md`.
- Reviewed the existing Web Installed page, tests, shared Catalog client and platform UI mapping.
- Added focused frontend tests; local npm build, lint, typecheck and test execution have not been performed in this connector-only workspace. Run `npm run check` before merge.

## Decisions

- `RustServer.Web` owns composition; Plugins and Catalog remain independently deployable.
- Unknown/missing versions are displayed as unknown; numeric-version comparison is deliberately conservative.
- Catalog errors never authorize inferences about Runtime/Baseline or disable otherwise safe Runtime actions.

---

# Iteration 135 — Runtime plugin Enabled/Disabled API

## Goal

Manage installed Oxide C# script activation independently of Git/Baseline.

## Added and updated

- `RustServer.Plugins`: `GET /api/runtime/plugins` lists logical C# plugin paths and `enabled`, `disabled` or `conflict` states.
- `PUT /api/runtime/plugins/state` unloads via RCON before disabling; enables the file before sending load. When Rust is stopped, only physical placement changes.
- File operations preserve `*.cs.disabled` during content updates and snapshot rollback.
- Toggle does not mutate Git Source, Release or Baseline.
- New API contract, focused tests, and GitHub Actions validation.

## Platform integration

Existing `RUSTSERVER_CONTROL_URL` and `RUSTSERVER_RCON_GRPC_DOCUMENTATION_URL` topology entries suffice.
No changes are required to Bootstrap, published paths, systemd units or runtime prerequisites.

## Deferred / validation

- UI Installed page, version integration, plugin Update feature.
- Live Oxide smoke test remains required before deploying.
- Implementation PR: https://github.com/sysdba925/RustServer.Plugins/pull/2

---

# Iteration 135 — Installed Oxide plugins screen

## Goal

Add a dedicated operator-facing page for observing and safely switching installed Oxide C# plugin file state, without coupling Runtime to Git deployment or catalog metadata.

## Added and updated

- RustServer.Web sidebar Plugins section expands into Installed, Deployment, and Catalog destinations. The existing Git Management screen is labeled Deployment and retains its `/dashboard/plugins` route.
- The new `/dashboard/plugins/installed` screen lists physical Oxide C# script states from RustServer.Plugins, with search, state filtering, Refresh, and loading/empty/error presentations.
- The single per-row Enable/Disable action is non-optimistic and re-reads backend state on success or failure; conflict entries cannot be switched.
- A failed RCON operation, including HTTP 502 after a successful file rename, shows the diagnostic and separately reported file state without claiming a verified Oxide Loaded/Unloaded state.
- Web uses the published `GET /api/runtime/plugins` and `PUT /api/runtime/plugins/state` contract from RustServer.Plugins PR #2. No Web-to-Catalog runtime identity inference is introduced.

## Current capability

The operator can inspect and toggle each installed script on a separate page, including while the deployment Baseline is not initialized. Git Source, Release, and Runtime Diff remain independent workflows.

## Deliberately deferred

- Installed/current-known version discovery and cross-service Catalog matching.
- Per-plugin Update, bulk Enable/Disable, and verified Oxide Loaded/Unloaded presentation.
- Changes to backend services, update semantics or Baseline.

## Validation

- Added focused Web tests covering Runtime client requests, search and state filtering, operation locking, HTTP 502 partial failure and post-operation refresh, navigation, and retry states.
- Reviewed published backend OpenAPI, semantic API contract, and current Web navigation.
- npm lint, TypeScript typecheck, Vitest execution, and production build have not yet been run in this session; they remain required before merging Web PR #3.

## Decisions

- Runtime's physical file state is the only source of truth for Enabled/Disabled. Successful RCON transport does not prove the plugin loaded.
- Keep Installed separate from Deployment and Catalog, including independent API loading.
- Preserve the established Deployment URL while replacing the old top tab switcher with expandable sidebar navigation.
