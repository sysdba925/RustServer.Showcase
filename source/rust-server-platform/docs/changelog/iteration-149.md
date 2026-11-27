# Iteration 149 — Catalog refresh running-state UX

## Goal

Keep the Catalog refresh dialog predictable during long-running version checks, while matching the darker RustServer Web visual system.

## Added and updated

- Site tabs (including Unsupported), source links, strategy choices and intervals become non-interactive while the request runs.
- An accessible close × replaces the text header Close button.
- Dialog/header/footer colors use a darker palette aligned with RustServer Web.
- A running indicator shows elapsed wall-clock time and an indeterminate progress animation.
- When the API completes, the indicator fills according to the number of returned results; updated, unchanged, failed and skipped are all counted.
- React test coverage now checks controls locked during a pending HTTP request and completion counts after its response.

## Current capability

Changes are merged into RustServer.Web `develop` via PR #17 (commit `895293d3`). They do not need backend changes or affect installed plugin files.

## Deliberately deferred

- Live per-plugin or per-site counts, live percentage and ETA require changes to the synchronous Catalog refresh API; the UI does not fabricate these values.
- No cancel endpoint, operation persistence or polling protocol was added.

## Validation

- Reviewed RustServer.Web Catalog dialog, styles and tests, plus `RustServer.PluginCatalog/docs/api-contract.md`.
- Static inspection of affected files and accessibility semantics completed.
- `npm run check` and staging visual verification are not executable through the GitHub connector and remain pending.

## Decisions

- Freeze site selection during refresh, rather than allowing navigation to suggest an interactive per-site progress view.
- Preserve the existing single POST contract; show honest indeterminate progress and elapsed time until a final result is available.
