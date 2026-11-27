# Iteration 144 — Operator installation from Parameter Store

## Added and updated

- `rust-clean.ps1` now reads the Operator connection configuration, SSH key,
  Rust/topology configuration, Auth credentials, GitHub tokens and development
  TLS from the designated `eu-central-1` Parameter Store paths using the
  `rustserver-installer` profile.
- The SSH key is materialized only on Windows at the configured `SSH_KEY` path
  with protected ACLs; it is never sent to the VM/VPS.
- The existing Operator helper writes the canonical Rust, topology and TLS
  files before the Installer starts; Bootstrap remains independent of AWS.
- Obsolete Operator connection and secret files are removed.

## Deliberately deferred

- Production Bootstrap, until a separate production TLS source is configured.

## Validation

- PowerShell syntax parse and `deploy/operator/tests/menu-tests.ps1` passed.
- `deploy/operator/tests/operator-tests.sh` and embedded Python/Bash syntax
  checks passed.
- Read-only AWS checks with decryption succeeded for the connection and TLS key
  parameters; a second batched check covered every remaining parameter. Only
  names and versions were displayed.

## Decisions

- Parameter Store owns all Operator-provided installation data; no checked-in
  or local connection/secret environment file is read by the Operator.
