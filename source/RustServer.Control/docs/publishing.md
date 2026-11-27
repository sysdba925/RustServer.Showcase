# Publishing GitHub Releases

The Visual Studio publish profiles under `src/RustServer.Control.Launcher/Properties/PublishProfiles/` are the release entry points. Publish the Launcher, not the API project:

- `Development.pubxml` creates a GitHub **pre-release**.
- `Production.pubxml` creates a regular GitHub **release** and displays a Windows confirmation dialog before any GitHub write.

The Visual Studio Publish button invokes MSBuild `PublishOnly`, while `dotnet publish` invokes `Publish`. Both profiles register their release-version and GitHub-upload targets for the applicable publish flow; without `PublishOnly`, Visual Studio can report a successful folder publish without creating a GitHub Release. A successful GitHub release publish includes the release creation step, not just the local publish output.

Both profiles build the Launcher and referenced API as `Release`, `net10.0`, `linux-x64`, framework-dependent. Before compiling Launcher, the selected profile asks [`scripts/publish.ps1`](../scripts/publish.ps1) for the next GitHub release version and passes it to MSBuild as the Launcher assembly's informational version. The profile removes its publish directory before `Publish`, then runs the same script to package the published files. The script verifies that the planned tag still matches the version selected before compilation; if tags changed during the build, publication fails instead of assigning a mismatched tag. It never invokes `dotnet publish` itself.

## Preconditions

Before creating an archive, the script requires all of the following:

- the current branch is `develop`;
- the working tree is clean;
- `origin` is `sysdba925/RustServer.Control`;
- `HEAD` exactly matches the current tip of its tracked remote branch; and
- `gh` is installed and already authenticated for `github.com` as `sysdba925`.

Authentication is checked non-interactively with the existing GitHub CLI session. The script never invokes `gh auth login` and never opens a browser, login dialog, or interactive GitHub authentication window. If the session is missing or expired, it fails with instructions to authenticate separately:

```powershell
gh auth login --hostname github.com
```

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

- `RustServer.Control-vX.Y.Z[-dev.N]-linux-x64.tar.gz`
- a sibling `.sha256` file in standard `SHA256  filename` format

The `RustServer.Control.Launcher --version` command displays the version
recorded in the compiled Launcher assembly, without loading configuration
or starting the HTTP server. For releases created by the publish profiles,
this is the same version as the GitHub tag (without the leading `v`).
No version file is created or committed to Git.

It uploads both through `gh release create`, targeting the verified commit. Only after that command succeeds, it deletes older GitHub Releases in the same channel so that two remain. Release deletion deliberately leaves Git tags intact, which prevents any historical version from being reused. A failed create never triggers retention cleanup.

## NetworkAccess line-ending safety

The release includes a fixed nftables boot guard and systemd helper unit.
Windows Git checkouts can convert these resources to CRLF even when the
repository files are LF. The Linux `nft -f` parser can reject the resulting
carriage returns as `unexpected junk`, preventing the privileged Helper and
Control API from starting.

The repository uses `.gitattributes` to require LF for `.nft`, `.service`,
and shell scripts. As an additional guarantee, `scripts/publish.ps1` converts
the **published copies** of the guard and service unit to UTF-8 without BOM
and LF-only newlines immediately before producing the release archive.
The script does not modify tracked source files. Missing or empty release
resources reject publication instead of producing a broken artifact.

To verify a dry-run archive, extract the guard from the tarball and inspect
its bytes: there must be no `0D` (carriage return) bytes in the `.nft` file.
On the target Ubuntu machine, check syntax with `sudo nft -c -f <guard-path>`
before starting the Helper.

## Safe local verification

To exercise an actual profile without creating or deleting GitHub Releases, add `GitHubReleaseDryRun=true`. It still publishes, validates all Git preconditions, fetches tags through `gh`, creates the archive and checksum, and prints the proposed version.

```powershell
dotnet publish src/RustServer.Control.Launcher -p:PublishProfile=Development -p:GitHubReleaseDryRun=true
```

The dry run needs a clean, synchronized `develop` checkout, just like a real release.

## Runtime entry point

The canonical published entry point is `RustServer.Control.Launcher` (or `RustServer.Control.Launcher.dll` under `dotnet`). It handles `--help`, `--version`, `config schema`, `config validate`, and `--network-access-helper`. The `--config PATH` command validates configuration and launches the API host; no arguments preserve environment-based startup.

The API `Program.cs` retains its existing service registrations, HTTP endpoints, and request/response declarations. Its public `RunWebHostAsync` method is called by Launcher, while `Main` supports local development and `WebApplicationFactory`. The API's internal structure is not refactored as part of the Launcher change. Linux systemd services must execute `RustServer.Control.Launcher.dll`; the bundled NetworkAccess helper service already points to that file.

## Shared topology and CLI configuration

The Control Launcher reads the platform-owned shared `/etc/rustserver/topology.env`
through `--config PATH` and `config validate --file PATH`. The canonical
example remains `rust-server-platform/config/topology.env.example`.
Control extracts its five required topology settings; other services'
`RUSTSERVER_*` fields in the same file are accepted but not interpreted.

`configuration/control.schema.json` is JSON metadata describing this ENV
interface, not a separate JSON configuration file. Existing environment-based
startup remains supported, and the API retains its runtime-specific validators.
