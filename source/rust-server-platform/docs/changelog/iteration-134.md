# Iteration 134 — EF Core single InitialCreate for PluginCatalog

## Goal

Make EF Core migrations the sole database schema authority for the resettable PluginCatalog development environment, replacing manually maintained PostgreSQL creation SQL and `EnsureCreated`.

## Added and updated

- RustServer.PluginCatalog contains one `InitialCreate` EF Core migration and baseline model snapshot, including `last_checked_date`, organization tables, constraints, indexes and media relationships.
- The Development schema tool now applies `MigrateAsync` and records `__EFMigrationsHistory`, rather than `EnsureCreated`.
- The Catalog-owned database provisioner creates a peer-authenticated PostgreSQL role/database, then generates SQL from the published EF InitialCreate using the root-owned verified binary and streams that SQL through stdin to an unprivileged peer-authenticated psql process only on an empty schema; re-invocation validates existing migration history/table presence without modification.
- Removed manual initial/create/upgrade SQL scripts. The verified first-install artifact provides SQL generation from the EF migration using the existing ASP.NET Core Runtime without installing an SDK on the VPS. The service user never reads the protected artifact.
- Updated schema smoke, persistence model and provisioning contract tests; documented regenerating the single migration after deliberately wiping the dedicated development DB.

## Current capability

A new development installation can create the full Catalog schema using the first and only InitialCreate migration while preserving Catalog-owned host/database/media provisioning boundaries. Normal API startup and updater release changes never automatically migrate or delete data.

## Deliberately deferred

- No upgrade migration sequence, automatic database reset/migration of populated schemas, production data preservation workflow, or cross-provider schema migration.
- Old manually created schemas without EF history are deliberately rejected by provisioner; the current development VM is intended to be recreated.

## Validation

- Reviewed repository source, EF mapping, provisioning script, and affected documentation for a single schema authority.
- Added PostgreSQL smoke and migration-script assertions. .NET SDK and PostgreSQL are not available in this session, so build, tests and fresh-VM first install remain unverified.

## Decisions

- Database resets are explicit development/operator actions, never implicit first-install recovery.
- On a fresh VPS the verified Catalog release's runtime executable generates InitialCreate SQL as root; the Catalog service account applies the SQL through peer-authenticated PostgreSQL stdin. Updater and Platform remain unaware of the database provider and model.

## Follow-up — Script identity and installed version integration

- `RustServer.PluginCatalog` PR [#21](https://github.com/sysdba925/RustServer.PluginCatalog/pull/21): add operator-editable `script_name` in the EF Core Code First model and existing single `InitialCreate` baseline; expose a read-only batch ScriptName-to-catalog-ID lookup; extend portable import/export with default-from-name and insert-only conflict semantics.
- `RustServer.Plugins` PR [#3](https://github.com/sysdba925/RustServer.Plugins/pull/3): expose nullable `installedVersion` from Oxide `[Info]` metadata in the existing Runtime Plugins API.
- Web joins the two independent APIs later; no backend-to-backend calls or modifications to Git, baseline, source, release, Rust lifecycle, Platform Bootstrap, or Updater.
- These are unmerged PRs. The current session could inspect repositories and amend contracts but could not run `.NET` build/tests or the Plugins OpenAPI generator; verify before merge. The development database must be deliberately recreated for the changed Catalog initial schema.
