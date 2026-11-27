# Iteration 155 — Fix Visual Studio Control Launcher GitHub release publishing

## Problem

After the Control release profiles moved from the Web API project to the Launcher, Visual Studio could publish the local files but would not create a GitHub Release: it runs the MSBuild `PublishOnly` target while both release-upload hooks were attached only to `Publish`.

## Changed

- `RustServer.Control` PR #10 (commit `7c92f74d50bf9187d74020064de12409525cf731`) updates both `Development.pubxml` and `Production.pubxml` to resolve release versions and invoke the existing GitHub upload script during Visual Studio `PublishOnly`, retaining CLI `Publish` behavior.
- Adds profile contract tests for both MSBuild entry points and clarifies the release publishing documentation.
- Existing GitHub CLI authentication, release versioning, archives, checksums, production confirmation and retention policy are unchanged.

## Deployment impact

No Bootstrap, systemd, Docker, API or runtime changes. An already completed local folder publish does not create a release retroactively. After syncing the Control repository and confirming the GitHub CLI prerequisites, the operator must run the Visual Studio Launcher publish profile again to create the release.

## Validation

Automated Control solution build and tests run in GitHub Actions on the merged commit. Visual Studio-specific end-to-end GitHub Release creation requires the Windows operator environment and was not performed from this change.
