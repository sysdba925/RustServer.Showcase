# Changelog

All notable changes to this project are documented in this file.

## Unreleased

### Added

- Added the unauthenticated `/health/ready` readiness endpoint with SQLite and
  EF Core schema validation.
- Added production listener and persistent SQLite configuration, a systemd unit,
  deployment environment template, and deployment documentation.

### Changed

- Startup now applies EF Core migrations before role and administrator bootstrap.
- Initial administrator credentials are required only for an empty database.
- `ADMIN_USERNAME` is now the sole source of the initial administrator name;
  the obsolete `Bootstrap:AdminUserName` configuration has been removed.
- The production deployment contract now identifies `/etc/rustserver/auth.env`
  as the sole persistent Auth environment file and documents its create-only
  Bootstrap lifecycle, required keys, ownership, and release persistence.


## Unreleased

- Add internal Admin/Moderator Steam roster.
- Seed Moderator and preserve revoked bootstrap Admin membership on restart.
- Document private routing.

- Remove the internal permissions API-key requirement and its authorization tests.

## Auth topology

- Require `RUSTSERVER_AUTH_URL` for the loopback listener; remove bundled listener defaults.
- Import topology in systemd, document explicit migration, and test configurable ports and invalid topology.
