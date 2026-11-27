# Iteration 137 — Plugin card hierarchy and Installed state switches

## Goal

Improve Plugin Details/Edit action alignment, reduce redundant Catalog metadata, and make Installed plugin state controls easier to identify, without changing backend contracts or runtime state semantics.

## Added and updated

- Align Back and Edit plugin in one top toolbar on Details; align Back, Cancel, and Save changes in one top toolbar on existing-plugin Edit.
- Promote Catalog-known version to the primary Library fact. Move Price below Folders beside Tags, with smaller, quieter typography.
- Avoid repeating the Site name when a source label is the same; retain clickable source URLs and distinct source labels.
- Replace the underlined Installed Enable/Disable action with a rectangular on/off switch, aligned vertically with a same-width state badge.
- Preserve Runtime API calls, read-after-write, pending/disabled guards, failure handling, and the separate physical file-state label.
- Update focused frontend tests for toolbar semantics, source de-duplication, and switch accessibility/state.

## Current capability

The Web presentation and interaction changes are scoped to the Catalog Details/Edit and Installed plugins views. No API contract, Rust lifecycle, deployment workflow, or persistent Catalog data is changed.

## Deliberately deferred

- No changes to Create plugin form, catalog import, backend operations, or other Plugins workflow surfaces.
- No replacement of backend physical file state with an inferred Oxide load state.

## Validation

- Reviewed current Web source, existing layout and Installed tests, relevant Platform UI guidance, and Plugins backend boundaries.
- Added or revised frontend assertions for the changed controls.
- Connector-only execution: npm run check and visual browser regression could not be executed in this session.

## Decisions

- Use the same square-corner top-level action sizing on Details/Edit; keep form-specific actions inside the Edit form.
- Keep read-only source names conditional to avoid displaying identical Site and Source labels.
- Use an accessible button with role=switch and aria-checked; no optimistic state updates.

---

# Iteration 137 — Display and edit Oxide C# script filenames

## Goal

Restore visible script filenames throughout the Installed Plugins and Plugin Catalog detail/edit views while retaining the compact Installed layout and exact Catalog ScriptName mapping.

## Added and updated

- Installed Plugins displays the actual Runtime script basename with a visually rendered `.cs` extension below the Catalog display name/author, or below its unmatched script name.
- The shared Plugin Catalog details page, whether opened from Catalog or inline from Installed, displays a C# file identity with a decorative file icon and `.cs` extension using the Catalog-owned `scriptName`.
- The Plugin Catalog editor exposes a text field named **Script name** with a visual `.cs` suffix outside the editable input. The `scriptName` request contains only the basename, with no extension.
- On Create, leaving Script name blank lets the Catalog derive it from the display name. On Update, an explicit nonblank value updates ScriptName; blank preserves an already unset identity and does not accidentally clear a configured identity.
- Add focused frontend tests to verify Runtime-vs-Catalog naming, filename presentation, editing, and payloads.

## Current capability

Operators can distinguish a plugin's friendly Catalog display name from its script identity and can correct Catalog ScriptName manually without inventing a Runtime file rename. Catalog ScriptName remains a metadata mapping; Installed remains the authority for actual script filenames and enabled/disabled status.

## Deliberately deferred

- No Rust Runtime file rename or modification from editing the Catalog mapping.
- No database or backend API changes, package upload, Git, Baseline, Release, Bootstrap or Updater changes.
- Clearing an existing ScriptName is not a supported Catalog PUT semantic; this frontend does not pretend otherwise.

## Validation

- Reviewed current RustServer.PluginCatalog `docs/api-contract.md` and existing Web components.
- Focused frontend tests are added to the Web changeset; build, lint, typecheck and test execution must be performed in a local checkout using `npm run check`.

## Decisions

- The `.cs` suffix is presentation only, not persisted in `ScriptName` and never sent in JSON.
- The Catalog identity displayed in details can differ from the installed Runtime basename; no automatic Runtime-to-Catalog rename is implied.
