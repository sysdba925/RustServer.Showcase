# Iteration 136 — Catalog plugin Details/Edit presentation

## Goal

Improve the readability and hierarchy of the PluginCatalog details screen and keep the existing Edit fields aligned with that presentation, without changing backend contracts, saved data, or catalog workflow semantics.

## Added and updated

- Recompose the Web Details view around a visible plugin identity header, full-width Library block, two-column Overview, Notes, Media gallery, and collapsible technical timestamps.
- Align existing-plugin Edit with the same structure; keep the Create form unchanged.
- Retain all existing source inputs, Price/Currency, segmented Known version including legacy handling, date-only calendar, Tags/Folders multi-select, optional Icon, Description/Notes, and Markdown editing/preview.
- Use the current RustServer dark/olive application palette and solid Edit/Delete action fills; keep irreversible Delete confirmation.
- Present catalog publication dates as DD.MM.YYYY, and created/updated instants with the time first, HH:mm DD.MM.YYYY. API/storage formats remain unchanged.
- Add focused frontend assertions for Details/Edit parity and display dates.

## Current capability

Changes are implemented on the Web review branch `ux/catalog-details-layout-b`. Existing API actions remain wired; this is a UI layout change only, not a new PluginCatalog capability.

## Deliberately deferred

- No PluginCatalog or other backend changes.
- No media-editing workflow inside an unsaved plugin Edit form; existing media management remains in Details.
- No Create form redesign or change to runtime installation/deployment semantics.
- Older `docs/ui/plugin-catalog-card.md` compact two-column/sidebar guidance has not yet been rewritten to reflect the later, user-approved Details/Edit layout.

## Validation

- Reviewed current Web Details, Editor, Gallery, UI CSS, frontend test fixtures, and existing `docs/ui/plugin-catalog-card.md`.
- Added targeted Web layout/date tests.
- Connector-only workspace: `npm run check` and visual browser regression have not been executed. Required before merge.

## Decisions

- Preserve the current forms' controlled inputs and validation; recompose only existing-plugin Edit and read-only Details.
- Preserve date-only ISO values in API requests and localized timestamps only at display time.
- Apply presentation changes through scoped CSS and a review branch rather than altering shared global styling or pushing directly to `develop`.

---

# Iteration 136 — Installed Plugins compact layout and contextual card

## Goal

Bring the Installed Plugins experience back to the agreed compact four-column prototype, without changing the underlying Runtime/Catalog integration or the user's Installed navigation context.

## Added and updated

- The Installed table presents **Plugin / Versions / State / Actions**; Installed and Catalog versions share one vertically stacked cell. Only a confirmed newer, comparable numeric Catalog version displays the green upward arrow.
- The Plugin cell shows the Catalog icon, name and author when matched. It omits the physical `.cs` path and otherwise shows the unmatched Runtime name with no fake Catalog link.
- Keep one main action per row: `↑ Update` when a newer Catalog version is known, otherwise `Upload / Change`. Place the existing Enable/Disable command discreetly below the state badge without changing its backend or failure behavior.
- Use a compact dark package-selection modal with drag-and-drop, a styled Choose file button and selected filename; accept `.cs` / `.zip`. Keep `Upload File` disabled because there is no published package-upload endpoint.
- Reuse the existing Plugin Details page in an in-place Installed context. Clicking linked Catalog name/author opens the card without changing the URL, browser history, search or state filter. `Back to Installed` restores the unchanged list. Catalog's own normal route continues to use `Back to catalog`.
- Add focused UI tests for the in-place route, preserved filtering, missing Catalog link and drag/drop selection.

## Current capability

A Catalog-matched installed script may open the real Catalog details from Installed and close back to Installed; unmatched scripts remain text-only. Operators can inspect paired versions and update signals in a compact layout while retaining independent Runtime Enabled/Disabled controls.

## Deliberately deferred

- No real script package upload, update/install mutation, or plugin management deployment: no published API exists for those operations.
- No changes to RustServer.Plugins, PluginCatalog, Bootstrap or Updater.
- No inferred runtime state, unknown-version update indicator, or guessed Catalog binding.

## Validation

- Reviewed the Web source, earlier agreed Installed prototype requirements and the published independent backend contracts.
- Tests added/updated. In this GitHub connector session no local build, lint, typecheck or test suite was executed. Run `npm run check` before merge and verify the page at runtime.

## Decisions

- Installed owns its own navigation context and state. The existing Catalog card is reused with an explicit in-place close callback rather than routing the user into the Catalog browser.
- Showing a replacement file picker does not imply a supported upload operation.
