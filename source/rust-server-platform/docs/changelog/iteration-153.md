# Iteration 153 — Retry unpublished Plugins build archives automatically

## Goal

Allow Visual Studio Development/Production publishing to recover cleanly when the Linux release archive was built locally but the GitHub Release was never created.

## Changed

- `RustServer.Plugins/scripts/publish.ps1` now regenerates exactly the selected version's local `.tar.gz` and `.sha256` when that version's tag does not exist on GitHub.
- Existing GitHub tags remain immutable and cannot be republished or have local artifacts overwritten for the same version.
- Other local historic archives and GitHub releases remain untouched.
- Added a Windows PowerShell test covering a retry, a partial archive/checksum pair, and rejection for an existing published tag.
- Updated publishing documentation.

## Deployment impact

No service binary/runtime settings, public API, Bootstrap provisioning or Nginx configuration changes are required. This affects developer/operator publish tooling only.

## Validation

Static GitHub review complete. Windows PowerShell test is provided but not executed from the GitHub connector; rerun Visual Studio publish to verify locally.

## Production service identity migration

- Production Bootstrap uses `rustserver` for the six application units and
  migrates their existing state, Release Apply cache and Rust runtime ownership
  without replacing file contents. It retains the Docker group and a numeric
  UID 1000 ACL for the unchanged Steam container.
- Auth's existing root-owned configuration is exposed to its Launcher through
  `LoadCredential`. RCON and GitHub credential mechanisms remain unchanged.
- Migration rejects hard-linked files and nested mounts. Runtime paths must be
  below `/srv/rust`; stop application services and game containers first.
- A container setting a restrictive file mode can mask inherited ACL rights;
  check permissions after independent Steam/Oxide updates and rerun Bootstrap
  before Release Apply if needed. Actual application and VM validation remains
  necessary.
- Linux file permission testing exposed that the original root-only RCON secret
  was unreadable by container UID 1000; the subsequent fix is described below.
- The isolated Linux container smoke test covers preserved data, repeated
  migration, two successive runtime writes, the Steam ACL, a restrictive ACL
  mask, and hard-link rejection; shell syntax and Compose configuration were
  checked. This does not replace systemd, application, or VM integration tests.

## Declarative Bootstrap reconciliation

- Reapply reviewed managed files, reconcile directory and secret metadata, and
  replace legacy runtime/state ACLs while preserving application data.
- Keep existing SSM-delivered persistent values and secrets; reconcile only the
  Updater's Platform-owned loopback, port and registry-path settings.
- Detect an existing complete Updater bundle without requiring a healthy running
  service before its units and credentials have been repaired.
- A disposable container smoke test exercises drift repair, repeat execution,
  persistent values, Updater refresh, ACL removal and managed file restoration.

## RCON secret group access

- Bootstrap preserves the RCON password as `root:rustserver` mode `0640` and
  writes the dynamically assigned numeric group ID to a root-owned environment
  file consumed by Control. Rust Compose adds that group to the existing UID
  1000 process; it does not grant the UID a named ACL.
- A disposable Docker test checks that UID 1000 cannot read a synthetic secret
  without the supplementary group, and that the real Compose service definition
  can read a synthetic file-based secret with that group. It also checks Compose
  interpolation and missing-GID rejection. Bootstrap smoke tests
  cover restoring the secret mode, group, GID and password on repeated runs.
- Restart Control and recreate Rust to activate the new configuration. Direct
  Compose commands must supply `RUSTSERVER_GID`; systems using Docker user
  namespace remapping require separate validation. No VM integration was run.
