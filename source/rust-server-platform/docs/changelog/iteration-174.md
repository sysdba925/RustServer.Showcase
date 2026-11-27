# Iteration 174 — Configurable Protected Paths for Rust installation

## Goal

Apply one fail-closed, operator-configurable Runtime path policy to both Control Release Apply and Manual Update. Preserve persistent server/operator data while permitting SteamCMD-generated Rust-owned `cfg/ai/` files to replace stale versions.

## Added and updated

- Added the Platform-owned `config/protected-paths.json` template, version 1, with `deny-rust`, `merge-preserve-existing`, and `replace-from-rust` rules. The template denies `server/` and `oxide/`, preserves existing `cfg/` files, and replaces the more specific `cfg/ai/` from the clean Rust archive/workspace.
- The Control-owned `ProtectedPathRules` loader requires an explicit absolute path from `RUSTSERVER_RELEASE_APPLY_PROTECTED_PATHS_FILE`. It rejects missing, malformed, unsupported, ambiguous and traversal-based rules, and symlinked configuration paths. `server/` and `oxide/` remain mandatory Rust-denied roots even if the file omits them.
- `RustRuntimeApplier` preflights the whole incoming source, destination tree, filesystem types, symlinks, path overlap and policy **before** creating any Runtime files. It stages replaced directories and activates them as clean units; for `merge-preserve-existing` it leaves existing files in place with bytes, timestamps and permissions unchanged. A more specific `cfg/ai/` rule replaces its entire generated subtree, including obsolete files.
- `ReleaseInstallationVerifier` applies the same file-backed policy. Ordinary and `cfg/ai/` files must match the clean Rust contents; preserved operator-owned `cfg/` files need to exist but are intentionally not hash-equal to the Rust defaults. Release Apply loads rules for verification; Manual Update Apply Rust validates them under the mutation lock before setting the flag indicating possible Runtime changes, then verifies with the same rule set.
- Bootstrap `80-prepare-host.sh` installs `/etc/rustserver/protected-paths.json` using the existing conservative `install-config.sh preserve` policy, owned by `root:rustserver` with mode `0640`. Repeated Bootstrap keeps operator edits. `85-provision-systemd.sh` validates presence/ownership and rejects conflicting path overrides; `rustserver-control.service` supplies the absolute environment variable. No `appsettings.json` changes.
- Follow-up Operator delivery fix: `deploy/operator/rust-clean.ps1` now explicitly transfers the repository-root `config/protected-paths.json` into the private Installer `config/` directory and allows **only that JSON file** through the strict path whitelist. `host-prepare` resolves the template from the actual Installer staging tree (not its parent). `host-systemd` continues installing the reviewed `rustserver-control.service` containing `RUSTSERVER_RELEASE_APPLY_PROTECTED_PATHS_FILE=/etc/rustserver/protected-paths.json`. The Bootstrap smoke uses the same staged layout instead of masking the missing Operator transfer.
- Added focused policy and full worker regressions, including an original published Rust archive with **no `cfg`**, subsequent SteamCMD workspace with **34 new `cfg/ai` files**, preserved operator `cfg/server.cfg` and nested configs, preserved `server/` and `oxide/`, successful Apply Rust and verification of the new Rust Build ID. Tests also cover missing/invalid policies before first write, unsafe source/target paths, denied roots, metadata preservation, and the shared Release Apply verifier.
- Expanded existing Control test fixtures to provide an explicit temporary policy file; production never silently falls back to default rules.
- Added a focused regression that a previously failed `ApplyRust` marked `RequiresReconciliation` retains that status across restart, cannot be retried or followed by Oxide automatically, and cannot be declared completed against an unverified build. Another test confirms invalid policy preflight leaves Runtime unchanged and does not mark Runtime as possibly modified.
- Added a narrowly scoped Platform GitHub Actions workflow validating shell syntax, JSON and Bootstrap reconciliation inside a disposable Ubuntu container. The smoke exercises initial installation, protected mode, custom rule persistence on re-run and systemd binding.

## Current capability

After Bootstrap host preparation and systemd provisioning, Control receives `RUSTSERVER_RELEASE_APPLY_PROTECTED_PATHS_FILE=/etc/rustserver/protected-paths.json`. Operators may edit the persistent JSON file without losing it on later Bootstrap runs. Both Manual Update and Release Apply require a valid policy before materializing Rust files; `cfg/ai/` is updated from Rust while existing operator-managed `cfg/` and persistent server/plugin directories are retained.

## Deliberately deferred

- **Existing Failed Apply Rust / RequiresReconciliation:** the implementation does not reset, retry, mark completed or reconstruct the current persisted failed workflow. A safe operator recovery requires inspection of the actual stopped Runtime and preserved Draft/workspace, independent checksum/build verification under these rules, and an explicitly authorized reconciliation decision. Existing domain transitions `ConfirmSafeToRetry` and `ConfirmCompletedAfterReconciliation` are not a public API and must not be invoked merely because the new code is deployed. If Runtime cannot be independently proven correct, the supported operator-controlled restoration path is to apply a verified published Release through Release Apply; that action is not triggered automatically.
- No live VM, SteamCMD, runtime modification or GitHub Release publication test was performed. Tests use disposable temporary filesystems and simulated backend operations.
- The public HTTP contract was not expanded, and the generated `openapi.json` / `docs/api-contract.md` were not edited.

## Validation

- Read both repositories' `AGENTS.md`, the approved Release Management and configuration contracts, existing Bootstrap/systemd and runtime-applier/verifier implementations.
- [Control CI run 42008369766](https://github.com/sysdba925/RustServer.Control/actions/runs/42008369766): release solution build, Linux x64 Launcher publish, focused PrepareRust / ApplyRust / ApplyOxide / PublishRelease suites, **321/321 Control tests**, and OpenAPI generator `--verify` passed.
- [Platform CI run 42007424080](https://github.com/sysdba925/rust-server-platform/actions/runs/42007424080): shell syntax, protected policy JSON parse, installation/reconciliation and preservation smoke in disposable Ubuntu container passed, including `git diff --check`.
- [Operator delivery and Bootstrap CI run 42014311562](https://github.com/sysdba925/rust-server-platform/actions/runs/42014311562) **passed**: PowerShell parsing and simulated `Send-InstallerScripts()` manifest (exact file set, missing policy rejected, symlink rejected, no SSH), shell syntax, JSON parsing, `git diff --check` and isolated Ubuntu Bootstrap smoke. The smoke confirms initial `root:rustserver 0640` installation, preservation of modified policy on repeated `host-prepare`, and updated Control systemd unit / environment variable after `host-systemd`. No Runtime, saved Manual Update state or live VM was accessed.
- Validation ran on GitHub Actions; no local full SDK test run or live integration test was claimed.

## Decisions

- Protect `server/` and `oxide/` in code independently of configuration. A more specific path rule outranks its parent; the default for paths with no matching rule is replacement from Rust.
- Fail closed if policy file is absent, unsafe or invalid. Do not create a default application-owned `appsettings.json` setting or silently substitute hard-coded defaults.
- Preserve existing `cfg/` entries in place to keep operator ACLs and timestamps; only replaced child roots are rebuilt cleanly.
- Reconciliation remains a separate, operator-authorized action. Changing the file policy does not retroactively prove the result of a previously failed Apply Rust.

## Commits

- Control initial implementation: [`8ea41f58`](https://github.com/sysdba925/RustServer.Control/commit/8ea41f586cab808c3e496fbe49290623ae73dc2a).
- Control test compatibility: [`beab8033`](https://github.com/sysdba925/RustServer.Control/commit/beab80338385e3e79022343bf8951e1162bd225b) and [`22790b57`](https://github.com/sysdba925/RustServer.Control/commit/22790b5781848d1d95de249e7915d40331d9bbd3).
- Control merge metadata preservation: [`10ab4844`](https://github.com/sysdba925/RustServer.Control/commit/10ab48446e1e7a05a6639f254a2b019a6b6ed5e5).
- Final Control recovery regression: [`8f5e45cc`](https://github.com/sysdba925/RustServer.Control/commit/8f5e45ccfcbad32f0816b295021568b0931a2033).
- Platform Bootstrap implementation: [`b4749f8d`](https://github.com/sysdba925/rust-server-platform/commit/b4749f8d77a1c03610a43da6f2790f7ef90b4b16) and smoke workflow [`d18fcc76`](https://github.com/sysdba925/rust-server-platform/commit/d18fcc766ba180522810da359dfa4d16023c4a22).
- Platform Operator delivery correction: [`9c516b2b`](https://github.com/sysdba925/rust-server-platform/commit/9c516b2be351cd40ee30ecc1fb351a109acaf430) and [`168bc7f7`](https://github.com/sysdba925/rust-server-platform/commit/168bc7f779d535498036db1db00273d43b61a9b5).
