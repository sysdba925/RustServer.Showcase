# Iteration 133 — Persistent catalog version-check date

## Goal

Record the date of each attempt to refresh a plugin's catalog-known version, including failed attempts, without introducing a version-check history or deployment state.

## Added and updated

- RustServer.PluginCatalog stores a non-null `LastCheckedDate` (`date`/`DateOnly`) on each plugin; never checked is `0001-01-01`.
- The refresh handler persists the UTC check date even on unsupported sources or provider failures; successful results return it alongside version metadata.
- The Catalog list and details DTOs expose the date. New plugins and JSON imports use the sentinel; ZIP exports retain it, and older ZIP archives restore with the sentinel.
- A separate, idempotent manual PostgreSQL upgrade script adds the column to existing populated databases; provisioning and normal updates remain validation-only.
- RustServer.Web shows `Last Check: Never` or its date under the per-row Check version action, and reloads the saved date after failed checks without hiding the error.

## Current capability

Operators can see when a plugin version was last checked, regardless of success, and that date remains after page reloads. No installed-version state is inferred.

## Deliberately deferred

- No automated or bulk scanning, scheduled checks, sorting controls, error status/history fields, or installed-version comparison.

## Validation

- Updated focused backend persistence, version-refresh and legacy ZIP compatibility tests, plus frontend success/failure UI tests.
- No local .NET, npm or PostgreSQL test execution was available in this session. The manual schema upgrade must be applied to an existing database before running the updated service.

## Decisions

- `LastCheckedDate` is always a UTC calendar date; its minimum value, rather than `null`, sorts consistently for never-checked imports and existing records.
- A failed version lookup does not change the known version or its publication date. The date of checking is independent of the catalog record's `UpdatedAt`.
