# Iteration 132 — Plugin catalog inline version refresh

## Goal

Allow operators to inspect and refresh the catalog-known plugin version directly from the Plugin Catalog table, without opening each plugin detail page.

## Added and updated

- RustServer.Web adds a Version column with the known version and an in-row Check version action.
- The POST refresh result updates the matching row's version and publication date without resetting filters or pagination.
- Each row distinguishes checking, updated, unchanged, and backend 422/503 failures. The action uses existing dark table styling.
- Removed the misplaced refresh action from the detail page.
- Added Storybook list scenarios with fake responses and frontend tests for success, unchanged, 422, and 503.

## Current capability

Operators can check the catalog-known version per plugin from the list. The feature uses the published PluginCatalog POST /api/plugins/{pluginId}/version/refresh contract. It does not query server-installed or deployed plugin versions.

## Deliberately deferred

- No bulk refresh of an entire catalog.
- No new backend endpoints or cross-service runtime version inference.

## Validation

- Reviewed RustServer.PluginCatalog/docs/api-contract.md for the published refresh semantics and status codes.
- Added automated UI tests and Storybook scenarios. Local npm build, tests, and interactive Storybook validation were not run in this session (no local checked-out repository or frontend dependencies).

## Decisions

- Keep the refresh command and its feedback on the Catalog list; treat version data as catalog metadata owned by RustServer.PluginCatalog.
