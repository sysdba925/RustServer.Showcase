# Publishing GitHub Releases

The Visual Studio Development and Production profiles in `src/RustServer.PluginCatalog.Launcher/Properties/PublishProfiles/` publish the Launcher and its referenced API as a framework-dependent
`net10.0` `linux-x64` archive for the RustServer Updater. The publish output includes
the Catalog-owned `provisioning/` scripts, configuration schema/example, host templates and
EF Core Code First model inside the API project. The publisher checks the required assets
and rejects shell scripts with CRLF before archiving; Git attributes also require LF.

Publishing requires a clean `develop` branch tracking `origin/develop` at its current
GitHub commit, GitHub CLI authenticated as `sysdba925`, Git, `tar.exe` and .NET 10.
Before compiling Launcher, each profile selects the next GitHub tag and embeds its version (without leading `v`) in the Launcher assembly. After publish, the publisher verifies the tag has not changed; no version JSON is maintained. Development uses
`vX.Y.Z-dev.N`, and Production uses `vX.Y.Z`. Production requires confirmation.
Existing GitHub releases are not deleted automatically.

For a dry run, use the desired Visual Studio profile with `GitHubReleaseDryRun=true`,
or run:

```powershell
dotnet publish src/RustServer.PluginCatalog.Launcher -c Release -r linux-x64 `
  -p:PublishProfile=Development -p:GitHubReleaseDryRun=true
```

A dry run still checks GitHub and creates an archive and SHA-256 sidecar in
`artifacts/releases/`, but does not create a GitHub Release. Existing local
artifacts are not overwritten. The profiles pass MSBuild's intermediate publish
output to the publisher, with its trailing directory separator removed.

Updater prepares the verified release and on first Install invokes the
Catalog-owned `provisioning/provision.sh install` for host, PostgreSQL service/role
permissions and media. EF Core creates the Catalog database and schema on the
first API startup with `EnsureCreatedAsync()`; no schema SQL files are shipped.
The `InitialCreate` migration is retained as compiled EF tooling for future
explicit migration-based installations, but is not executed in this rollout. Update and Rollback do not repeat host provisioning. The publisher does not connect
to a deployment host.

## CLI and Linux runtime

The canonical installed entry point is `RustServer.PluginCatalog.Launcher.dll`.
It supports `--help`, `--version`, `config --help`, `config schema --format json`,
`config validate --file PATH [--format text|json]`, and `--config PATH` to start the API.
CLI-only commands do not instantiate the API host or initialize PostgreSQL.
`--version` reads the embedded Launcher assembly informational version.

The existing provisioning-owned `/etc/rustserver/plugin-catalog/plugin-catalog.env`
remains the single runtime configuration file, with strict unquoted `KEY=VALUE`
syntax (full-line comments and blank lines allowed, no shell execution).
The versioned schema and separate example are included in `configuration/`.
The Launcher validates and passes file values to the existing API configuration/DI;
the API retains database creation and readiness checks on server startup.

The Catalog-owned systemd unit calls Launcher with an explicit `--config` path.
Host provisioning recognizes and backs up the previous Catalog-managed unit before
installing the updated unit; unrecognized custom units remain unchanged.
