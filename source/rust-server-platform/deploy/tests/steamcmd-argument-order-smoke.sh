#!/usr/bin/env bash
set -Eeuo pipefail

Main() {
    local root script
    root="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd -P)"
    script="$root/docker/steamcmd/scripts/update-rust.sh"

    grep -Fqx -- \
        '/home/steam/steamcmd/steamcmd.sh +force_install_dir /server +login anonymous +app_update 258550 validate +quit' \
        "$script" || {
        echo 'SteamCMD must set force_install_dir before login' >&2
        return 1
    }
}

Main "$@"
