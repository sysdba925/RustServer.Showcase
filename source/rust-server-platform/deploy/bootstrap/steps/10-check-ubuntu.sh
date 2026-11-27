#!/usr/bin/env bash
# Reject unsupported hosts before touching installed packages.
set -Eeuo pipefail

step_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)"
source "$step_dir/../../common/logging.sh"

# Check whether this server can run RustServer.
Main() {
    Log INF 'Checking Ubuntu version and architecture'
    CheckUbuntu
    Log SUC 'Ubuntu 24.04 x86_64 is available'
}

# Confirm the operating system and architecture are supported.
CheckUbuntu() {
    if [[ ! -r /etc/os-release ]]; then
        Log ERR 'Cannot read /etc/os-release'
        return 1
    fi

    source /etc/os-release
    if [[ "${ID:-}" != ubuntu || "${VERSION_ID:-}" != 24.04 ]]; then
        Log ERR 'Ubuntu 24.04 is required'
        return 1
    fi
    if [[ "$(uname -m)" != x86_64 ]]; then
        Log ERR 'x86_64 architecture is required'
        return 1
    fi
}

Main "$@"
