# Iteration 139 — Installed plugin vertical state switch

## Goal

Simplify plugin state indication and action in the Installed list into one compact, vertically oriented control.

## Added and updated

- Replace the separate Enabled/Disabled state badge and horizontal ON/OFF control with one vertical square-corner switch, using track color and vertical thumb position.
- Hide visible Enabled/Disabled/ON/OFF wording inside each normal state cell; keep the accessible switch label and `aria-checked` state for assistive technologies.
- Preserve explicit Conflict warning because conflicting file state cannot be toggled.
- Keep existing Runtime mutation requests, read-after-write refresh, pending-state locking, physical-state error reporting and state filtering unchanged.
- Update Installed UI tests for accessible checked state, no redundant text, disabled-while-pending protection and 502 physical-state handling.

## Current capability

Installed lists render a single centered vertical switch per enabled/disabled plugin: green at the top for enabled, neutral dark at the bottom for disabled. Conflict remains non-interactive and explicitly identified.

## Deliberately deferred

- No backend contract or runtime workflow modifications.
- No changes to the separate State filter, list totals or error diagnostics.

## Validation

- Reviewed Installed Web code and existing state-toggle tests.
- Updated tests to cover control semantics and remove obsolete badge/text expectations.
- GitHub connector-only session: `npm run check` and visual browser regression were not executed.

## Decisions

- Retain a semantic `role="switch"` button and meaningful nonvisible accessible names, even though normal state cells have no visible text.
- Keep the last confirmed backend state visible through the switch while an operation is pending; never toggle optimistically.
