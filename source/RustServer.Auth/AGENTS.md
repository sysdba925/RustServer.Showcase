# RustServer.Auth — Agent instructions

## Application ownership

This repository owns only Auth application code, API endpoints, database/Identity
behavior, its configuration schema and parser, the executable CLI Launcher, and
release artifact publishing.

All host infrastructure is external. Assume the service is started in an
already-provisioned runtime with necessary directories, permissions, identity,
secrets, networking and lifecycle controls. Do not create, maintain or
install systemd units, reverse-proxy configuration, deployment scripts,
Bootstrap steps, or host infrastructure documentation in this repository.
Do not modify other RustServer repositories as part of Auth work.

## Runtime contract

The application reads its existing external `auth.env` file through the
standard CLI Launcher (`--config PATH`). The schema is `configuration/auth.schema.json` and the single readable example
is `configuration/auth.env.example` (placeholders only). Both must be included
in the published Launcher output.
The listener comes exclusively from the externally supplied
`RUSTSERVER_AUTH_URL`: HTTP loopback with explicit port, without fallback.
Do not create a second Auth URL source or hardcode an address or port.
Auth and antiforgery cookies always use CookieSecurePolicy.Always. Never
introduce a configuration switch permitting cookies without the Secure flag.
The existing Auth runtime validations remain authoritative.

Help, schema and validation commands must never initialize ASP.NET Core,
access the database or modify state. The local development `.env` and the
Launcher's externally provided `auth.env` MUST use the same application-owned
`AuthConfigurationContract` ENV parser and field definitions. Do not add a
second ENV parser library or silently ignore malformed input. For local
startup, preserve process-environment precedence over `.env` values.
Preserve the existing development startup and Auth test-host behavior.

Release publication produces a self-contained set of framework-dependent
Launcher and API runtime files; the application does not install or activate
the resulting artifact. Preserve current version selection, archive naming,
checksums and GitHub release retention behavior.

Use readable C# formatting: four-space indentation and braces on every
if/else/for/foreach/try/catch block, including single-statement branches.
Do not introduce new CLI commands, unrelated refactors, or mandatory CI/CD
checks unless explicitly requested. Tests and verification are a separate
user-directed task.
