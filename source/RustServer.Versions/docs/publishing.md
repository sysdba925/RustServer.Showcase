# Publishing GitHub Releases

The Visual Studio publish profiles in `src/RustServer.Versions.Launcher/Properties/PublishProfiles/` are the release entry points. Publish Launcher, not the API project:

- `Development.pubxml` creates a GitHub **pre-release**.
- `Production.pubxml` creates a regular GitHub **release** and displays a Windows confirmation dialog before any GitHub write.

Both profiles build the Launcher and its referenced API as `Release`, `linux-x64`, framework-dependent. Before compiling Launcher, the profile asks [`scripts/publish.ps1`](../scripts/publish.ps1) for the next GitHub release version and embeds it as the Launcher assembly version. After publish, the same script verifies that the selected tag has not changed, then archives the published Launcher output. The script never invokes `dotnet publish` itself.

## Preconditions

Before creating an archive, the script requires all of the following:

- the current branch is `develop`;
- the working tree is clean;
- `origin` is `sysdba925/RustServer.Versions`;
- `HEAD` exactly matches the current tip of its tracked remote branch; and
- `gh` is installed and already authenticated for `github.com`.

Authentication stays in the local GitHub CLI credential store. No token or credential is written to this repository.

## Version policy

Only tags matching these formats participate in version selection:

| Channel | Tag format | Selection |
| --- | --- | --- |
| Development | `vMAJOR.MINOR.PATCH-dev.N` | Uses the next production patch and increments `N`. With no release tags this starts at `v0.1.0-dev.1`. |
| Production | `vMAJOR.MINOR.PATCH` | Starts at `v0.1.0` and increments the highest stable patch. |

After `v0.1.0` is released, Development starts the next line at `v0.1.1-dev.1`. Existing tags are queried from GitHub before a version is selected, and a matching tag is never reused.

## Artifacts and retention

The script creates these ignored local files in `artifacts/releases/`:

- `RustServer.Versions-vX.Y.Z[-dev.N]-linux-x64.tar.gz`
- a sibling `.sha256` file in standard `SHA256  filename` format

It uploads both through `gh release create`, targeting the verified commit. Only after that command succeeds, it deletes older GitHub Releases in the same channel so that two remain. Release deletion deliberately leaves Git tags intact, which prevents any historical version from being reused. A failed create never triggers retention cleanup.

## Safe local verification

Run the PowerShell version tests:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File tests/Publish.Versioning.Tests.ps1
```

To exercise an actual profile without creating or deleting GitHub Releases, add `GitHubReleaseDryRun=true`. It still publishes, validates all Git preconditions, fetches tags through `gh`, creates the archive and checksum, and prints the proposed version.

```powershell
dotnet publish src/RustServer.Versions.Launcher -p:PublishProfile=Development -p:GitHubReleaseDryRun=true
```

The dry run needs a clean, synchronized `develop` checkout, just like a real release.

## CLI and runtime configuration

The installed process entry point is `RustServer.Versions.Launcher` (or `dotnet RustServer.Versions.Launcher.dll`). It implements `--help`, `--version`, `config --help`, `config schema --format json`, and `config validate --file PATH [--format text|json]` without initializing the API.

The Bootstrap provisions two separate files that Versions needs. The `--config PATH` command takes the path to `topology.env`; both startup and `config validate --file PATH` read the `rust-server.env` file from **the same directory**. No shell `source`, exported per-field variables, or extra Versions-specific runtime JSON file is required. When staging a topology candidate elsewhere, stage a matching `rust-server.env` alongside it.

| Bootstrap-provisioned file | Versions-owned fields | Use |
| --- | --- | --- |
| `/etc/rustserver/topology.env` | `RUSTSERVER_VERSIONS_URL`, `RUSTSERVER_VERSIONS_BIND_HOST`, `RUSTSERVER_RCON_GRPC_URL` | Versions listener and address of the standalone RCON gRPC service |
| `/etc/rustserver/rust-server.env` | `RUST_SERVER_PATH` | Locate the installed Rust and Oxide version metadata on disk |

Minimal, Versions-specific examples are committed as `src/RustServer.Versions.Api/configuration/topology.env.example` and `src/RustServer.Versions.Api/configuration/rust-server.env.example`. They list **only the fields Versions consumes**. The complete, authoritative Bootstrap examples remain `rust-server-platform/config/topology.env.example` and `rust-server-platform/docker/rust-server/.env.example`; the local samples must not replace those full files in a platform installation. The configuration schema shipped with Versions is `src/RustServer.Versions.Api/configuration/versions.schema.json`; it declares both files and their consumed fields. Other platform-owned `RUSTSERVER_*` and `RUST_SERVER_*` settings remain outside Versions' responsibility.

For example, the relevant entries in the **two separate files** are:

```dotenv
# topology.env
RUSTSERVER_VERSIONS_URL=http://127.0.0.1:5113
RUSTSERVER_VERSIONS_BIND_HOST=127.0.0.1
RUSTSERVER_RCON_GRPC_URL=http://127.0.0.1:50051
```

```dotenv
# rust-server.env
RUST_SERVER_PATH=/srv/rust/server
```

The `RUST_SERVER_PATH` value resolves to `steamapps/appmanifest_258550.acf` and `RustDedicated_Data/Managed/Oxide.Rust.dll` below that installation root, replacing the old systemd Bash path exports when starting through Launcher. Versions does **not** open a WebRCON socket to the game server: its existing gRPC client reaches the standalone RCON service using `RUSTSERVER_RCON_GRPC_URL`. The RCON service separately uses `RUSTSERVER_RCON_URL` and its password file to connect to the running Rust server.

```bash
dotnet RustServer.Versions.Launcher.dll config validate --file /etc/rustserver/topology.env --format json
dotnet RustServer.Versions.Launcher.dll --config /etc/rustserver/topology.env
```

The CLI validates the ENV syntax, duplicates, unsupported keys and missing or empty Versions fields in both files; it also requires `RUST_SERVER_PATH` to be absolute. Existing API startup validation continues to check URL and IPv4 bind-host constraints, without duplication. No-argument API startup remains available for local development and existing tests. The platform-owned systemd service must be switched from the API DLL to Launcher separately; this PR does not edit other repositories.

The `--version` command reads the compiled Launcher informational version without loading configuration. A release published through the profiles reports its selected GitHub tag without the `v` prefix. No version JSON file is needed.
