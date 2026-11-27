#!/usr/bin/env bash
# Output READY or MISSING; reject partial installations.
set -Eeuo pipefail

step_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)"
source "$step_dir/../../common/logging.sh"

# Check whether Updater is ready or needs a first installation.
Main() {
    local base=/opt/rustserver/updater
    if [[ -L "$base/current" ]]; then
        local target
        target="$(readlink -f -- "$base/current")"
        [[ "$target" == "$base/releases/"* && -d "$target" &&
           -f "$target/api/RustServer.Updater.Launcher.dll" &&
           -f "$target/executor/RustServer.Updater.Executor.dll" ]] ||
            { Log ERR 'Updater current bundle is incomplete'; return 1; }
        printf 'READY\n'
        return
    fi
    if [[ -e "$base/current" ]]; then
        Log ERR 'Updater current is not a symlink'
        return 1
    fi
    if [[ -d "$base/releases" ]] &&
        find "$base/releases" -mindepth 1 -print -quit | grep -q .; then
        Log ERR 'Updater release exists without current; manual review required'
        return 1
    fi
    if systemctl list-unit-files rustserver-updater.service --no-legend |
        grep -q '^rustserver-updater.service'; then
        Log ERR 'Updater systemd unit exists without current'
        return 1
    fi
    printf 'MISSING\n'
}

Main "$@"
