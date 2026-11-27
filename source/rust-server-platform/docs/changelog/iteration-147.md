# Iteration 147 — Installed Plugins state buttons

## Goal

Replace the tall vertical Runtime plugin switches with compact state buttons consistent with the square, borderless RustServer.Web visual system.

## Added and updated

- Installed Plugins State column uses a stable-width icon-and-label button: checkmark + Enabled, circle-minus + Disabled.
- While a state request or mandatory refresh is running, the same disabled button shows a progress spinner and Enabling… / Disabling….
- Conflict and unavailable file states remain non-actionable.
- Updated focused React tests for icon labels, disabled pending behavior, post-mutation refresh and errors.

## Current capability

Operators can read the observed physical plugin file state and click the same button to request the opposite state. Existing Runtime API actions and refresh/error guards are preserved.

## Deliberately deferred

- No backend or API contract changes, Oxide loaded-state verification, deployment changes, or real upload implementation.
- The intermediate state indicates a local request in progress, not backend operation progress.

## Validation

- Reviewed InstalledPluginsPage, CSS, tests, Plugins public API contract, and platform UI state guidance.
- **Pending local execution:** `npm run check` and Storybook/deployment visual inspection; the GitHub connector does not execute the local toolchain.

## Decisions

- Use a square-cornered, borderless action button rather than a vertical switch or link.
- Keep icon, label and width stable within each table row; block duplicate requests.
