# Iteration 151 — Local multi-service GitHub Release publisher

## Goal

Provide one Windows operator launcher next to `rust-clean.ps1` that publishes selected RustServer service releases without opening Visual Studio or duplicating service-owned publication logic.

## Added and updated

- Added `deploy/operator/publish-services.ps1` with multi-selection of Control, Plugins, Web, Snapshots, Versions, Rcon, PluginCatalog, Auth and Updater.
- Added adjacent `publish-services.cmd` for double-click startup.
- Uses each .NET project's existing `Development`/`Production` PublishProfile (including Updater's bundled executor); uses the existing Web PowerShell publisher.
- Dry Run is the interactive default. Preview/copy plans do not build; `-Services` CLI runs a Dry Run unless `-Publish` is explicitly passed.
- Real publications are sequential; the launcher stops on first failure and prints Success/Failed/Not started. Each publisher retains its Git/GitHub validation and Production confirmation.
- Added operator usage documentation and a regression test with fake publishers (no remote services or real release operations).

## Current capability

An operator can start `deploy/operator/publish-services.cmd`, choose individual services or all, and run either a safe Dry Run or the existing service-specific release pipeline in Development or Production.

## Deliberately deferred

- No centralized version allocation, cross-repository transaction or rollback of already published GitHub Releases.
- No remote deployment, Updater operation or Production-host access.
- No changes to application PublishProfiles or publishing policies.

## Validation

- Reviewed all nine service repositories, existing `scripts/publish.ps1` entry points, PublishProfiles and publishing documentation.
- Added a Windows PowerShell syntax/plan/success/failure-stop test. This environment cannot run Windows PowerShell or .NET and Node builds; operator-side execution remains to be verified.
- No real publication, deletion, installation or cleanup was executed.
