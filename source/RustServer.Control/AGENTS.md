# RustServer.Control — Agent Instructions

Before starting a task in this repository, read this file completely.

## Repository responsibilities

This service owns the Control API.

Public API artifacts:

- `openapi.json`
- `docs/api-contract.md`

The running service exposes the generated contract at `GET /openapi.json`.
Swagger UI is available in the Development environment at `/swagger`.

The committed artifacts are generated from the production ASP.NET API. Update them with:

```powershell
dotnet run --project tools/RustServer.Control.ApiContractGenerator
```

Verify them without writing files with:

```powershell
dotnet run --project tools/RustServer.Control.ApiContractGenerator -- --verify
```

Tests are in `tests/RustServer.Control.Tests`.

The shared project changelog is in `../rust-server-platform/docs/changelog/`. When a changelog update is required, determine the highest existing `iteration-NNN.md` file and create the next numbered iteration file. Do not modify an existing iteration file, and do not create an iteration when no changelog update is required.

## Definition of Done

A task is not complete until all applicable checks below have been performed.

1. Implement the requested change while preserving existing behavior unless the task explicitly changes it.
2. Run the complete `RustServer.Control.Tests` suite. Add or update tests whenever behavior changes. Do not modify tests only to conceal a regression.
3. For every HTTP API change, verify routes, methods, request and response models, status codes, field names, types, and nullability. The ASP.NET implementation, tests, `openapi.json`, and `docs/api-contract.md` must describe the same contract.
4. Regenerate the contract artifacts after a public API change, then run the generator with `--verify`.
5. For a meaningful implementation change, create the next numbered iteration changelog file with the entry; do not modify the highest existing iteration or duplicate an entry.
6. Before reporting completion, build the solution, run all tests, verify the contract artifacts, and report any remaining problem.

`openapi.json` is the machine-readable API contract. `docs/api-contract.md` is a generated human-readable rendering of that same contract; neither file is edited by hand.

## Launcher and web-host architecture

- Follow the Launcher/API separation in section 13 of `rust-server-platform/docs/contracts/application-configuration-contract.md`; no restriction on the size of `Program.cs`.
- `RustServer.Control.Launcher` is the production executable, owns the CLI dispatcher and
  NetworkAccess helper, and is the only release publish project.
- `RustServer.Control.Api` owns the existing ASP.NET host, endpoint mappings and
  shared configuration schema/validator. Leave the existing API setup in `Program.cs`;
  postpone endpoint/composition refactoring to a separate PR. No caller-assembly reflection.
- Run existing API tests and verify OpenAPI; do not add CLI-specific tests for separation.

## Code and configuration layout

- The platform-owned `/etc/rustserver/topology.env` is the single source of service URLs and bind hosts. Its canonical example is `rust-server-platform/config/topology.env.example`; Control must not maintain another copy.
- `--config PATH` and `config validate --file PATH` read the shared ENV file. Control extracts its five required fields and permits other services' `RUSTSERVER_*` entries.
- `src/RustServer.Control.Api/configuration/control.schema.json` describes the ENV fields and syntax for CLI schema discovery; it is not a runtime JSON configuration file.
- Keep the configuration CLI limited to the existing agreed commands; do not expand it
  or add CLI-specific tests unless the task explicitly requests them.

## Service topology

Read Auth's address exclusively from `RUSTSERVER_AUTH_URL`, supplied by the
platform-owned `/etc/rustserver/topology.env`. No hardcoded service port, URL,
legacy `ServerPermissions:AuthBaseUrl` fallback or second source of truth.
Auth, Control and Nginx must consume the same value. Missing/invalid topology
fails startup with an actionable error. Test non-default ports and configuration
validation; coordinate topology changes with Auth and platform.
