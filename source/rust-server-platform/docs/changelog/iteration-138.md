# Iteration 138 — Unified Add/Edit Plugin card

## Goal

Align Add Plugin with the latest View/Edit card layout without losing any Create field or workflow.

## Added and updated

- Use one shared `PluginEditor` JSX composition for Add and Edit: action toolbar, icon/identity hero, Library, Overview, Notes, and media placeholder.
- Preserve editable Name, Author, Script name, Icon, Sources/Site/Label/URL, Price/Currency, known Version, publication date, Tags, Folders, Description, Markdown preview and Notes.
- Create uses its own hints and Create plugin action. Back and Cancel return to Catalog, and post-create technical facts remain visible only in Edit/Details.
- Existing Create validation, API request shape, optional generated Script name, image upload, and partial-create error handling stay unchanged.
- Add focused tests for complete Add layout and Create payload behavior.

## Current capability

Add Plugin and Edit Plugin now share the same responsive design and component markup; only mode-specific actions and saved-record information differ.

## Deliberately deferred

- No new backend capabilities, plugin installation or deployment changes.
- No persisted data conversion or Gallery editing before plugin creation.

## Validation

- Inspected RustServer.Web source and tests, PluginCatalog `docs/api-contract.md`, and Platform `docs/ui/plugin-catalog-card.md`.
- Added new layout and Create payload assertions.
- No npm or browser runtime was available via GitHub connector; `npm run check` and visual regression remain unexecuted.

## Decisions

- Remove only the duplicated Create JSX, preserving shared state and validation.
- Let future Add/Edit styling changes flow through one reusable layout.
