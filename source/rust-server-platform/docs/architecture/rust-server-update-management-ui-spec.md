# RustServer.Web — Update Management UI Specification

**Status:** Agreed UX concept; implementation details pending.

**Scope:** Full-screen Update Management workspace for RustServer.Control (Rust + Oxide), as implemented in RustServer.Web.

**Backend source of truth:** `rust-server-platform/docs/architecture/rust-server-release-management.md`. This document specifies UX and does **not** replace that architecture or prescribe API endpoints, storage, or Command Handlers.

## 1. Navigation and layout

- The existing **Server** area retains **Configuration**, **Runtime**, and **Operations** for regular server administration.
- **Operations** remains the normal place for frequent **Start / Stop / Restart**.
- **Open Update Management** enters a separate, full-page workspace, with the ordinary sidebar/navigation hidden. **Do not implement as a popup/modal.**
- The Update Management workspace includes two prominent top-level tabs, in this order: **Manual Update**, **Release Apply**. **Direct Update** is visually secondary (small control at the end/right) because it may be removed in future.
- Keep installed-state information visible in the workspace: installed Rust Build ID, Oxide version, current published Release if one is applied, or **No release applied**, and server running/stopped state.
- Workflow stage navigation and operation controls are separate: the workflow navigation shows completion/next-step emphasis, while operation buttons execute work.
- No normal app navigation inside the full-screen workspace; exit behavior and necessary in-workspace access to server start/stop for manual testing require final UX detailing.

## 2. Manual Update workflow

Stage navigation order:

1. **Source**
2. **Update Rust**
3. **Apply Rust**
4. **Oxide**
5. **Create Release**

The operator may open stages to inspect them regardless of completion, but an operation can execute only when validated backend prerequisites are satisfied. Moving between stages is a **deliberate operator action**, never an automatic redirect after an operation finishes.

### 2.1 Source

- Manual Update **does not select/switch published Releases**. It shows which Release is currently installed, if any.
- If no suitable published Release is applied, the operator goes to **Release Apply**, applies a chosen Release, then returns to Manual Update.
- Returning from Release Apply **does not automatically request or validate state**. Manual Update provides a deliberate **Check State** action that queries the backend. If the source is valid, Source becomes **Completed** (green), and Update Rust is highlighted as the next step.
- Source is not inferred from runtime files or an arbitrary local checkout; Release Apply establishes the clean known starting point under the backend architecture.

### 2.2 Update Rust

- SteamCMD updates a **clean temporary Rust Workspace**, **not Runtime**.
- Display visible operation feedback: progress indicator (determinate if trustworthy progress is available; otherwise indeterminate) and server-provided SteamCMD logs/details.
- Following successful SteamCMD Update, Control creates the clean **Rust Draft Archive** and metadata before Apply Rust. Show progress/status for archive creation too.
- After completion, mark Update Rust complete, disable its completed operation button, highlight **Apply Rust**, but do not navigate there automatically.
- Informational view/link to available Rust/Steam updates may exist; it **does not select a specific version for SteamCMD**. Exact discovery UX is TBD.

### 2.3 Apply Rust

- Apply the already-prepared Rust Workspace to Runtime; **do not create the Rust Draft here** and do not re-extract the Draft unnecessarily.
- Show operation progress (determinate if available, otherwise indeterminate), logs and detailed errors.
- After success, mark completed, disable the action, highlight **Oxide**.

### 2.4 Oxide

- Opening the Oxide workflow stage **does not automatically fetch available versions**.
- Provide an explicit **Load Versions** button, with optional **Refresh** to retry/update results. Only the operator action invokes the backend query for versions from its configured source.
- Show version identifiers, release dates, known Rust compatibility, and **Unknown** where compatibility is not confirmed. The operator chooses the version.
- After **Apply Oxide**, show short activity spinner/operation status and detailed success or error, without requiring a large percentage progress bar.
- On confirmed successful application of Oxide, backend validation makes **Create Release** available and highlighted.
- There is **no separate operator-controlled Test Passed toggle/stage**. The operator decides whether actual server testing is sufficient; the UI does not claim to have verified gameplay/server correctness automatically.

### 2.5 Create Release

- Enable only when backend confirms Rust/Oxide pair, required archives and metadata are ready. Button is a deliberate publish action.
- Show **multi-stage progress** for validation, manifest preparation, GitHub Release creation, upload of archive assets and manifest, and publication verification. Long-running stages may show indeterminate progress with stage labels; where available, show real byte-based upload progress.
- The architectural Release uses separate `rust.zip`, `oxide.zip`, `manifest.json` assets, **not one combined Rust+Oxide archive**.
- After successful publication the newly published pair is recorded as applied, and workspaces are cleaned per backend architecture. Show completion and allow normal exit.
- A publication failure **must not automatically rerun SteamCMD or discard intact prepared Draft assets**. Surface the error; backend reality controls what retry is safe.

## 3. State, validation, and visual feedback

- **Backend is the source of truth** for installed state, workflow readiness, operation outcomes and errors. React/tab state is only presentation.
- State check is explicitly initiated by **Check State** at Source when returning from Release Apply, rather than requiring an automatic request on every tab switch. Operation responses provide refreshed validation and advance the workflow state.
- Completed stage: **green** stage indicator; completed operation button **disabled**. Next actionable stage: visually highlighted (e.g. light blue/orange). Remaining stages remain browseable but guarded against execution.
- Do not automatically navigate to the next stage on completion.
- Every stage reserves a visible **Operation Details / Error** area, with detailed backend error text (not only generic toast or browser console). Present an **OK** acknowledgement for failure.
- After OK, reset the **failed operation's UI state** to the entry point appropriate to the **actual backend state**; do not pretend files were rolled back. Preserve successful completed steps and artifacts when valid.
- All potentially long-running operations provide spinner/progress and current status; avoid an unresponsive appearance.

## 4. Interactions between Release Apply and Manual Update

- **Release Apply** installs an existing published pair as specified by Control's architecture; **Manual Update** prepares a new pair starting from the applied published Release.
- After initial Release Apply, Manual Update's Source is not automatically marked complete until **Check State** confirms it.
- An operator can intentionally return to **Release Apply** and re-apply **any published Release, including the same one**. This is an explicit reset boundary for the in-progress Manual Update workflow: on successful re-apply, previously prepared Manual progress is **invalidated/reset**, and the operator starts again with Source → Check State.
- Such an explicit replacement may invalidate Draft/workspace state. Backend must define safe cleanup/invalidation, but the UI must **not** silently retain a 'Completed' state for steps belonging to the earlier Manual attempt.
- Merely viewing/switching tabs **does not** reset progress. A failed Apply Release **does not** count as a successful reset; UI should reflect verified backend state.
- The UI should warn when an explicit Apply Release will discard/invalidate pending Manual work. Exact dialog wording/details remain to be designed.

## 5. Direct Update

- Visually secondary to Manual Update and Release Apply.
- Preserves existing direct SteamCMD update semantics; per the backend architecture, Direct Update does not create Release/Draft and leaves installed state as **No release applied**.
- Because it mutates Runtime, UI must not imply it preserves an in-progress Manual workflow. Exact conflict/exit rules are to be designed with backend guards.

## 6. Server lifecycle and security of operations

- The Update Management workspace initially opens from a stopped server. File-changing Apply actions should require backend confirmation of a safe server state.
- Manual Update may require starting the game server for testing **before publishing**. The UI must support this workflow without faking a 'tested' flag. The exact design for Start/Stop and plugin maintenance during this full-screen workspace remains open.
- Do not define navigation restrictions as security: backend validates every destructive or mutating operation and rejects conflicts with actionable errors.

## 7. Deferred design questions (not yet agreed)

1. Exit / cancel / resume rules for unfinished Manual Update, including whether leaving is allowed without discarding Draft.
2. Placement of server **Start / Stop** for testing while in full-screen Update Management, and access to plugin updates during tests.
3. Exact Release Apply page layout and state transitions.
4. API response shapes, operation polling, logging transport, progress calculations, retries and cancellation semantics.
5. Detailed rule for clearing or retaining physical artifacts after re-applying a Release and handling partial failures.
6. Specific naming and placement of the optional informational Steam update/version view.

## 8. Acceptance criteria for the Web implementation

- Full-screen workspace hides normal sidebar and displays the two principal tabs plus minor Direct Update entry.
- Manual Update shows a five-step explicit navigation with correct green-completed / next-highlighted visual model.
- Manual Source displays current Release or no-release condition, provides **Check State**, and does not allow Manual Update itself to choose a source Release.
- Oxide versions load only on explicit **Load Versions / Refresh**.
- SteamCMD/archives/Apply/publish show appropriate progress and backend errors on-page.
- No automatic next-stage navigation and no operator 'Test Passed' control.
- Successful re-Apply Release, including the identical release, invalidates the prior Manual workflow; mere tab-switching does not.
- Backend validation is authoritative; UI never equates visual reset with runtime rollback.

**Implementation precedence:** In case of conflict, the existing Control Release Management architecture governs backend behavior; this UX specification governs agreed screen structure/interactions. Reconcile contradictions explicitly before implementation.
