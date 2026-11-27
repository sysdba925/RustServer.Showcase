# Manual Update — layout prototype V1

Open `prototype-v1.html` directly in a browser. V6 remains unchanged; V7 retains its Release Apply flow and adds the Manual Update workspace. All actions and server states are local simulations. No API requests, actual SteamCMD execution, runtime changes or publication occur.

This layout review intentionally uses native HTML without CSS, including no shared visual shell because Update Management hides ordinary navigation. Colored Unicode status markers and text represent completed/next/pending states; final button colors are deferred until styling.

## Behavior

- Source → Update Rust → Apply Rust → Oxide → Create Release. Navigation and execution are separate; success does not navigate automatically.
- Manual Update starts with its own ready demo source Release. Begin directly with Check State; Release Apply is not required. The source still needs explicit validation before Update Rust.
- Update Rust simulates clean source restoration, SteamCMD, Draft archive creation and metadata validation. Apply Rust uses the retained Workspace.
- Alternatively, Keep current Rust reuses the validated clean source archive and installed Build ID. Rust preparation/application show completed by reuse; SteamCMD is skipped.
- Oxide versions load only on Load Versions / Refresh. Unknown compatibility is visible and permitted.
- Create Release requires the installed pair, clean archives and metadata. It simulates individual validation, manifest, creation, asset upload, verification and cleanup stages. Publication does not re-apply Rust.
- Each stage has Operation Details / Error, a running indicator and explicit OK acknowledgement. Simulated failures preserve valid completed work and Draft assets. No UI reset claims a file rollback.
- Release Apply and Manual Update are independent simulations, as requested for this layout review. Applying any Release (including a placeholder) never replaces the Manual source, invalidates its progress, or changes its installed-state display. Reload the page to start a fresh Manual attempt.
- Prototype Start / Stop allows testing before publication and guards file-changing actions while running. Placement remains proposed, not an architectural decision. There is no Test Passed toggle.

## Boundaries and unresolved items

The local command model validates prerequisites independently of navigation. It represents the backend responsibility; it is not a production backend or agreed API contract. Actual progress transport, partial mutation recovery, cancellation/resume, plugin navigation and final exit rules remain deferred by the UI specification. Demo operations commit their local result only on success and do not model partial filesystem writes. Demo dates and compatibility are labeled as such. Exit explains its pending behavior and retains the attempt.

For this layout review, the user explicitly requested decoupling Release Apply from Manual Update. The prototype therefore seeds a known source and keeps the two demos independent; this does not change the production architecture's source and invalidation rules. The architecture's Oxide-only flow is exposed through reuse on Update Rust without adding a sixth stage.

## Validation

Install Playwright with Chromium, then run:

```sh
node docs/ui/prototypes/server-release-management/manual-update/prototype-v1.smoke.cjs
```

The smoke test exercises direct Manual entry, explicit source validation, no automatic navigation/loading, full update, Oxide-only reuse, error acknowledgement/retry, publishing failure retention, and isolation from Release Apply before and after Check State (including placeholder releases).

Sources: `docs/architecture/rust-server-release-management.md`, `docs/architecture/rust-server-update-management-ui-spec.md`, and the accepted `../release-apply/prototype-v6.html`.

Dependency-free command-model regression:

```sh
node docs/ui/prototypes/server-release-management/manual-update/prototype-v1.model-test.cjs
```

Validation performed for this change: the model regression, inline JavaScript syntax checks and `git diff --check` passed. The browser smoke test was added but could not run in the authoring environment: Chromium was unavailable and the browser download returned an invalid archive. Browser visual/interaction verification remains pending.
