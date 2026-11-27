#!/usr/bin/env bash
# Initial Updater installation; Windows selects and transfers the release.
set -Eeuo pipefail

script_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)"
source "$script_dir/../common/logging.sh"

# Run the requested Bootstrap phase.
Main() {
    (( EUID == 0 )) || { Log FTL 'Root privileges required'; return 1; }

    case "${1:-}" in
        prepare)
            (( $# <= 2 )) || { Log ERR 'Unexpected arguments'; return 2; }
            RunStep 10-check-ubuntu.sh
            RunStep 20-install-system-software.sh
            RunStep 25-install-terminal-tools.sh
            RunStep 30-prepare-directories.sh
            RunStep 40-configure-updater.sh "${2:-}"
            ;;
        status)
            [[ $# == 1 ]] || return 2
            bash "$script_dir/steps/45-updater-state.sh"
            ;;
        install)
            [[ $# == 2 && "$2" =~ ^v(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(-dev\.(0|[1-9][0-9]*))?$ ]] ||
                { Log ERR 'Invalid Updater release tag'; return 2; }
            [[ "$(bash "$script_dir/steps/45-updater-state.sh")" == MISSING ]] ||
                { Log ERR 'Updater is already installed or incomplete'; return 1; }
            RunStep 50-install-updater.sh "$2"
            ;;
        configure-updater)
            [[ $# == 1 || ( $# == 2 && "$2" == refresh ) ]] || return 2
            RunStep 60-configure-updater-service.sh "${@:2}"
            ;;
        host-prepare)
            [[ $# == 1 ]] || return 2
            RunStep 80-prepare-host.sh
            ;;
        host-rust-directories)
            [[ $# == 1 ]] || return 2
            RunStep 82-prepare-rust-snapshot-directories.sh
            ;;
        host-runtime)
            [[ $# == 1 ]] || return 2
            RunStep 83-install-runtime-assets.sh
            ;;
        host-systemd)
            [[ $# == 1 ]] || return 2
            RunStep 85-provision-systemd.sh
            ;;
        host-nginx)
            [[ $# == 1 ]] || return 2
            RunStep 90-provision-nginx.sh
            ;;
        verify)
            [[ $# == 1 ]] || return 2
            RunStep 70-verify-updater.sh
            ;;
        *)
            Log FTL 'Expected prepare, status, install TAG, configure-updater, host-prepare, host-rust-directories, host-runtime, host-systemd, host-nginx, or verify'
            return 2
            ;;
    esac
}

# Run one step and stop if it fails.
RunStep() {
    local name="$1" status
    Log INF "Running $name"
    if bash "$script_dir/steps/$name" "${@:2}"; then
        Log SUC "$name completed"
    else
        status=$?
        Log ERR "$name failed (exit $status)"
        return "$status"
    fi
}

Main "$@"
