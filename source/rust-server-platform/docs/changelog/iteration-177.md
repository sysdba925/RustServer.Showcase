# Iteration 177 — Installed plugins and catalog demo

## Goal

Make the existing Installed and Catalog pages browsable in the Web demo.

## Added and updated

The Plugins fixture contains 35 scripts across enabled, disabled and conflict states. The Catalog fixture contains 84 fictional entries organized into seven folders with five tags and three sources. A batch script-name lookup joins the two collections.

## Current capability

Browse and filter either list, change enabled placement in page memory, paginate the catalog and open plugin details from either page.

## Deliberately deferred

Catalog editing, version checks, uploads, archives and deployment workflows are outside this change.

## Validation

Both Web builds passed. Chrome rendered both demo routes and exercised installed state filtering, enrichment and details, catalog paging, search by name and description, combined filters and detail navigation.

## Decisions

Preserve the existing UI classifications and keep runtime files and catalog metadata in separate demo fixtures.