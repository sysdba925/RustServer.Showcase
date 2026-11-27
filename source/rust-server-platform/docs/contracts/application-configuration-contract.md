# Application Configuration Contract

## 1. Purpose

This document defines a mandatory configuration interface for all RustServer applications.

The purpose of this contract is to allow any deployment tool, Bootstrap process, CI pipeline, or Shell script to discover an application's supported commands, validate configuration, and launch the application without knowing its internal configuration fields.

**Core principle: The application owns its configuration schema, parsing, defaults, and validation. Deployment tools only deliver files and invoke standard commands.**

This contract applies to all new applications and to existing applications as they adopt the standardized interface.

## 2. Configuration Ownership

Each application MUST:

- Define and own its configuration model.
- Read its configuration directly from a file.
- Validate configuration using its own model and validation rules.
- Provide a machine-readable configuration schema.
- Expose its supported CLI commands and arguments through `--help`.
- Use identical parsing and validation rules during configuration validation and normal startup.
- Report missing, invalid, duplicate, and unsupported configuration fields.
- Never silently ignore unknown configuration fields.

Deployment tools MUST NOT:

- Implement application-specific configuration parsing or business validation.
- Duplicate the application's required-field lists or default values.
- Convert configuration fields into independent environment variables.
- Execute configuration files using Shell `source` or `eval`.
- Modify configuration values without an explicit contract.

## 3. Standard CLI Interface

Every application MUST implement the commands defined in this section.

### 3.1 CLI Help and Discovery

The following commands MUST be supported:

```bash
myapp --help
myapp config --help
myapp config validate --help
myapp config schema --help
myapp --version
```

The `--help` command MUST:

- List available commands and subcommands.
- Describe supported command-line arguments and options.
- Indicate required and optional arguments.
- Describe accepted argument values and available formats.
- Display usage examples.
- Work without a configuration file.
- Work without valid application credentials.
- Exit with code `0`.
- Never start the application server or modify system state.

Every subcommand MUST support its own `--help` option.

Example root help output:

```text
Usage:
  myapp [--config PATH]
  myapp config <command> [options]

Commands:
  config validate    Validate a configuration file
  config schema      Display the configuration schema

Options:
  --config PATH      Load configuration from a file
  --help             Display help
  --version          Display application version
```

Example validation help output:

```text
Usage:
  myapp config validate --file PATH [--format FORMAT]

Arguments:
  --file PATH        Configuration file to validate (required)
  --format FORMAT    text or json (default: text)
  --help             Display command help
```

The `--version` command MUST identify the installed application build.

CLI help describes commands and arguments. Configuration schema describes the fields inside configuration files. These are separate interfaces and MUST NOT be confused.

### 3.2 Configuration Schema

```bash
myapp config schema --format json
```

The command MUST:

- Output the application's configuration contract as valid JSON.
- Describe every supported configuration field.
- Identify required and optional fields.
- Identify field types, validation constraints, and defaults.
- Identify secret references without exposing secret values.
- Operate without starting the application server.
- Return a standard exit code.

The schema MUST be derived from the same configuration definition used by the application validator.

It MUST NOT be maintained as an independent, manually duplicated list.

### 3.3 Configuration Validation

```bash
myapp config validate --file /etc/myapp/config.json
```

The command MUST:

1. Open the file specified by `--file`.
2. Parse it using the application's configuration parser.
3. Validate all mandatory fields.
4. Validate field types and allowed values.
5. Reject unknown or duplicated fields.
6. Validate relationships between configuration fields.
7. Validate required filesystem paths and external secret references.
8. Report defaults used for omitted optional fields.
9. Return a standard exit code.

The command MUST NOT start the application server, create databases, provision dependencies, modify files, or perform deployment actions.

Configuration validation MUST be read-only.

### 3.4 Machine-Readable Validation

```bash
myapp config validate --file /etc/myapp/config.json --format json
```

This command MUST perform the same validation and return a structured JSON result.

Example:

```json
{
  "valid": false,
  "file": "/etc/myapp/config.json",
  "errors": [
    {
      "code": "CONFIG_REQUIRED",
      "field": "database.host",
      "message": "Required configuration field is missing"
    }
  ],
  "warnings": []
}
```

The result MUST identify invalid fields and explain their expected requirements.

Secret values MUST never appear in validation output.

### 3.5 Application Startup

```bash
myapp --config /etc/myapp/config.json
```

The application MUST:

1. Load the specified configuration file.
2. Apply the same parsing and validation rules used by `config validate`.
3. Refuse startup when configuration is invalid.
4. Start application services only after successful configuration validation.

Startup MUST NOT rely on a Shell script exporting configuration values.

The configuration file is the explicit source of application settings.

## 4. Configuration File Formats

The application MAY support one or more of the following formats:

| Format | Typical use |
|---|---|
| JSON (`.json`) | Structured application configuration |
| TOML (`.toml`) | Human-readable structured configuration |
| ENV (`.env`) | Flat `KEY=VALUE` configuration |

Each application MUST explicitly declare the supported formats through its configuration schema.

All supported formats MUST follow the same semantic validation rules.

An application MUST NOT use a different parser or interpretation of the same configuration file between validation and startup.

There is no requirement to convert an existing application to JSON solely to implement this contract.

### Environment Files

Applications supporting `.env` MUST define the accepted syntax.

At minimum, the parser MUST:

- Accept `KEY=VALUE` entries.
- Define how empty values, comments, and quoted values are handled.
- Reject duplicate and unsupported keys.
- Reject malformed lines.
- Treat file contents strictly as data, never executable Shell code.

Compatibility with systemd `EnvironmentFile` syntax MUST be explicitly established if the same file is also consumed by systemd.

## 5. Required Fields and Defaults

The application schema is authoritative.

Every field MUST declare:

- Field name.
- Data type.
- Whether it is required.
- Default value, if any.
- Validation constraints.
- Whether the field contains a secret or a secret reference.

Missing required fields MUST cause validation failure.

Missing optional fields MAY use declared defaults.

However, defaults MUST NOT be silently applied during validation.

The validation result MUST report which default values were selected.

A default value MUST NOT substitute for a missing mandatory field.

## 6. Filesystem and Secrets

### 6.1 Configuration Locations

On Linux, persistent application configuration SHOULD be stored under:

```text
/etc/<application>/
```

Application binaries SHOULD be installed separately, for example:

```text
/opt/<application>/
```

Persistent application state SHOULD be stored under:

```text
/var/lib/<application>/
```

Configuration files MUST remain independent of replaceable application builds.

### 6.2 Secrets

Sensitive values SHOULD be provided through dedicated secret files or a supported credential mechanism, such as systemd `LoadCredential`.

Ordinary configuration files SHOULD contain secret references rather than secret values.

The application MUST validate:

- Whether required secret references are configured.
- Whether referenced files exist when required.
- Whether the application identity can read the credentials.
- Whether filesystem permissions are compatible with the declared security policy.

Secret contents MUST never be printed by help, schema, validation, diagnostic, or startup commands.

If a credential is available only inside a systemd service context, runtime validation MUST execute with equivalent credentials and permissions.

### 6.3 Filesystem Permissions

Deployment tools own installation-time filesystem operations.

The application owns the definition of which paths and access rights it requires.

The application validator MUST report insufficient permissions without attempting to repair them.

Configuration validation MUST NOT change ownership, permissions, or file contents.

## 7. Standard Exit Codes

All applications MUST use the following exit codes for configuration CLI commands:

| Exit code | Meaning |
|---|---|
| `0` | Success, including `--help` and `--version` |
| `1` | Configuration validation failed |
| `2` | Invalid command arguments, unreadable input, or validation infrastructure failure |

A failed validation MUST always return a nonzero exit code.

Human-readable diagnostics MUST be written to standard error.

When `--format json` is requested, machine-readable results MUST be written to standard output without additional log messages.

## 8. Deployment Integration

The deployment system MUST treat configuration as an immutable candidate until validation succeeds.

The standard workflow is:

1. Retrieve configuration from the configured external source.
2. Save the contents to a temporary candidate file.
3. Invoke the installed application's `config validate --file` command.
4. Stop immediately if validation fails.
5. Install the validated file at its persistent configuration path.
6. Start or restart the application with `--config` pointing to that file.
7. Preserve the last known working configuration when validation or activation fails.

The deployment system MUST NOT require knowledge of individual application configuration fields.

### Example Shell Integration

```bash
#!/usr/bin/env bash
set -euo pipefail

APP="/opt/myapp/current/myapp"
CANDIDATE="/run/myapp/config.candidate.json"
ACTIVE="/etc/myapp/config.json"

"$APP" config validate --file "$CANDIDATE"

# Deployment tooling performs controlled file activation here.
# The previous working configuration must be preserved.

"$APP" --config "$ACTIVE"
```

The example illustrates the CLI contract, not a complete atomic deployment or rollback implementation.

Shell scripts are responsible for orchestration and file delivery only.

Application-specific validation logic MUST remain inside the application.

## 9. Build Requirements

Every published application build MUST include its configuration CLI implementation.

Automated CI/CD checks are not required by this contract. Do not add or enable
CLI-specific GitHub Actions workflows solely to adopt it. Verification may be
performed manually or on demand without hosted CI/CD.

## 10. Contract Versioning

The configuration interface defined by this document is shared across RustServer applications.

Applications MAY evolve their individual configuration schemas independently.

The application schema MUST identify its own schema version.

Breaking configuration changes MUST be explicitly versioned and tested.

A deployment process MUST validate configuration using the actual application build being installed or launched, not an unrelated version of the application or a duplicated Shell schema.

## 11. Mandatory Architecture Rules

1. **One application-owned configuration schema.**
2. **One parsing and validation implementation for validation and startup.**
3. **One explicit configuration file path passed through the CLI.**
4. **Standard CLI help, schema, validation, startup, and version commands.**
5. **Standard exit codes across all applications.**
6. **No application-specific validation rules in Bootstrap or Shell.**
7. **No silent defaults, ignored fields, or hidden configuration changes.**
8. **No side effects during help, schema, or configuration validation.**
9. **No secret values in logs, diagnostics, help, or schema output.**
10. **No activation of configuration that has failed validation.**
11. **Configuration contracts must be included in published builds.**

## 12. Application Entry Point Architecture

- CLI commands MUST be implemented in dedicated classes or modules.
- CLI routing MUST be centralized in a single command dispatcher.
- Web server initialization MUST be separated from CLI command execution.
- CLI commands MUST NOT initialize the web server or its hosted services.
- For ASP.NET web applications, a dedicated Launcher executable project is REQUIRED by section 13. Non-web applications MAY retain a single executable project.

## 13. Separate CLI Launcher and Development Layout

### 13.1 Launcher and Web Host

For every ASP.NET web application adopting this contract:

- The solution MUST contain a separate executable **Launcher** project (for example, `MyApp.Launcher`) and a separate web application project (for example, `MyApp.Api`).
- The Launcher MUST be the canonical installed process entry point, delegating CLI commands to a dedicated dispatcher and web startup to the API project.
- The API project MUST expose a callable web-host entry point for the Launcher. The size and internal layout of either project's `Program.cs` are not prescribed by this contract.
- The Launcher MUST identify the requested mode exclusively from the supplied command-line arguments. `--help`, `--version`, `config schema`, and `config validate` MUST execute and exit without creating the web host or hosted services; `--config PATH` MUST validate the file and start the web host only after successful validation.
- Unknown or incomplete commands MUST produce exit code `2`; they MUST NOT silently start the web server.
- Application code MUST NOT use reflection, `Assembly.GetEntryAssembly()`, test-host detection, or caller-assembly checks to choose between CLI and web startup.
- The CLI and the web host MUST share one configuration parsing and validation implementation. Separating projects MUST NOT introduce another configuration schema or duplicate validation rules.

### 13.2 Publishing and Linux Startup

- Publish the **Launcher project**, not the API project, as the application's deployable entry point (for example, `dotnet publish MyApp.Launcher.csproj`).
- Its published output MUST include all API runtime dependencies, the application-owned configuration schema, CLI resources, and build-version metadata required by `--version`.
- The application `systemd` unit and deployment tooling MUST invoke the Launcher executable. The same executable MUST support both the standard CLI commands and web-server startup; publishing or installing the API separately MUST NOT be required.

**Implementation note — displaying the published version (informational, not a new requirement).**
When adding `--version` to an application, the preferred approach is to report the
version embedded in its compiled executable/assembly, rather than maintain a
separate `version.json` beside the application. A release publisher can choose the
next GitHub tag **before compilation**, pass the corresponding version into the
build, and use the same tag when publishing the artifact. For .NET on Linux with
framework-dependent publishing, this information normally belongs to the managed
`Launcher.dll` (for example, `AssemblyInformationalVersion`), **not** an `.so`
file; native-compiled applications may embed it in their native binary instead.
`--version` reads the embedded version without loading application configuration
or starting the server. This note does not require matching Git tags and binary
versions in every build, nor changing Git-tracked version files or CI/CD.

### 13.3 Readable Configuration

- The supported configuration fields, requiredness, types, defaults, and constraints MUST be discoverable by reading a **separate, human-readable configuration-schema file** in the application's source tree (for example, `configuration/app.schema.json`), rather than searching C# source or relying on generated CLI output alone.
- Include a separate, readable example configuration file (for example, `configuration/app.example.json`) showing the expected fields. The real deployment configuration MUST remain a separate file passed with `--config PATH`, outside replaceable application binaries.
- The schema file MUST be the authoritative definition consumed by schema output and configuration validation; it MUST be included in published builds and MUST NOT be redefined as a second independent field list in code.
- The Launcher refactoring MUST NOT expand the supported CLI commands, configuration fields, or validation responsibilities. Do not add dedicated CLI test classes, projects, or automated CI/CD jobs solely for this restructuring unless explicitly requested.

This contract establishes a stable configuration interface between applications, deployment tooling, CI pipelines, and Linux service management.