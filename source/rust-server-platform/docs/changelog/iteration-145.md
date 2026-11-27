# Iteration 145 — Auth initial-admin configuration consolidation

## Added and updated

- Bootstrap now validates `auth.env` with Bash as data and no longer inspects
  Auth's SQLite database or its users.
- `ADMIN_USERNAME` is the sole source of the initial Auth administrator name.
- Existing authoritative `auth.env` files may retain the legacy
  `Bootstrap__AdminUserName` key; Bootstrap ignores it and does not rewrite the
  file.

## Validation

- Bootstrap regression coverage verifies legacy-file preservation and that
  environment values are never evaluated as shell code.

## Decisions

- Database state remains application-owned. Bootstrap enforces the
  `auth.env` file contract only; `RustServer.Auth` enforces the initial-admin
  requirement when its database is empty.
