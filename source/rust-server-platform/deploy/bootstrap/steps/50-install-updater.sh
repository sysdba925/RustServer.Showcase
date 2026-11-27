#!/usr/bin/env bash
# Verify and stage one immutable paired Updater Release.
set -Eeuo pipefail

step_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)"
source "$step_dir/../../common/logging.sh"

# Verify and place the selected Updater release.
Main() {
    [[ $# == 1 ]] || { Log ERR 'Missing release tag'; return 2; }
    local tag="$1"
    local file="RustServer.Updater-$tag-linux-x64.tar.gz"
    local archive="$step_dir/../../artifacts/$file"
    local checksum="$archive.sha256"
    local releases=/opt/rustserver/updater/releases

    [[ -f "$archive" && -f "$checksum" ]] ||
        { Log ERR 'Release archive or checksum missing'; return 1; }
    [[ ! -e "$releases/$tag" && ! -L "$releases/$tag" ]] ||
        { Log ERR 'Release directory already exists'; return 1; }

    [[ "$(stat -c '%s' "$archive")" -le 536870912 ]] ||
        { Log ERR 'Updater archive exceeds maximum size'; return 1; }
    [[ "$(stat -c '%s' "$checksum")" -le 1048576 ]] ||
        { Log ERR 'Updater checksum exceeds maximum size'; return 1; }
    VerifyChecksum "$archive" "$checksum" "$file"
    install -d -m 0755 -o root -g root -- "$releases"
    StageRelease "$archive" "$releases/$tag" "$tag"
    ln -s "releases/$tag" /opt/rustserver/updater/current
    Log SUC "Paired Updater Release $tag staged"
}

# Check the download against its published checksum.
VerifyChecksum() {
    local archive="$1" checksum="$2" expected="$3"
    local line
    line="$(cat -- "$checksum")"
    # Publisher writes the checksum with Windows CRLF.
    line="${line%$'\r'}"
    [[ "$line" =~ ^[0-9a-fA-F]{64}\ \  ]] ||
        { Log ERR 'Invalid checksum format'; return 1; }
    [[ "${line:66}" == "$expected" ]] ||
        { Log ERR 'Checksum filename mismatch'; return 1; }
    (cd -- "$(dirname -- "$archive")" &&
        sha256sum --check --status -- "$(basename -- "$checksum")") ||
        { Log ERR 'Updater archive SHA-256 mismatch'; return 1; }
}

# Check that the release includes all required components.
ValidateBundle() {
    local root="$1" tag="$2" path
    for path in \
        api/RustServer.Updater.Api.dll \
        api/RustServer.Updater.Launcher.dll \
        api/RustServer.Updater.Launcher.runtimeconfig.json \
        api/RustServer.Updater.Launcher.deps.json \
        api/appsettings.json \
        api/configuration/updater.schema.json \
        api/wwwroot/console/index.html \
        api/wwwroot/console/assets/console.js \
        api/wwwroot/console/assets/console.css \
        executor/RustServer.Updater.Executor.dll \
        systemd/rustserver-updater.service \
        systemd/rustserver-updater-executor.socket \
        systemd/rustserver-updater-executor@.service \
        systemd/rustserver-updater-recovery.service; do
        [[ -f "$root/$path" && ! -L "$root/$path" ]] ||
            { Log ERR "Bundle missing $path"; return 1; }
    done

    jq -e --arg tag "$tag" '
        .formatVersion == 1 and .releaseVersion == $tag and
        .updaterEntrypoint == "api/RustServer.Updater.Api.dll" and
        .executorEntrypoint == "executor/RustServer.Updater.Executor.dll" and
        .launcherEntrypoint == "api/RustServer.Updater.Launcher.dll"
    ' "$root/rustserver-updater.bundle.json" >/dev/null ||
        { Log ERR 'Invalid paired release manifest'; return 1; }

    /usr/bin/dotnet "$root/api/RustServer.Updater.Launcher.dll" \
        config validate --file /etc/rustserver/updater.env ||
        { Log ERR 'Updater runtime configuration validation failed'; return 1; }
    Log SUC 'Configuration: Valid'

    local version
    version="$(/usr/bin/dotnet "$root/api/RustServer.Updater.Launcher.dll" --version)" ||
        { Log ERR 'Unable to read Updater version from Launcher'; return 1; }
    [[ "$version" == 'RustServer.Updater '* ]] ||
        { Log ERR 'Unexpected Updater Launcher version output'; return 1; }
    version="${version#RustServer.Updater }"
    [[ "$version" =~ ^v?[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.-]+)?(\+[0-9A-Za-z.-]+)?$ ]] ||
        { Log ERR 'Invalid Updater version reported by Launcher'; return 1; }
    [[ "$version" == v* ]] || version="v$version"
    Log SUC "Updater version: $version"
}

# Unpack the release without replacing an installed version.
StageRelease() (
    local archive="$1" destination="$2" tag="$3"
    local working
    working="$(mktemp -d /opt/rustserver/updater/.updater-stage.XXXXXXXX)"
    trap 'rm -rf -- "$working"' EXIT

    tar -xzf "$archive" -C "$working" \
        --no-same-owner --no-same-permissions
    [[ "$(du -sb "$working" | cut -f1)" -le 1073741824 ]] ||
        { Log ERR 'Release exceeds extraction limit'; return 1; }
    ValidateBundle "$working" "$tag"
    chown -R root:root "$working"
    chmod -R go-w "$working"
    chmod -R a+rX "$working"
    mv -T -- "$working" "$destination"
)

Main "$@"
