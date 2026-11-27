#!/usr/bin/env bash
# Prepare base directories without modifying existing application data.
set -Eeuo pipefail

step_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)"
source "$step_dir/../../common/logging.sh"

# Prepare the directories used by RustServer.
Main() {
    Log INF 'Preparing RustServer base directories'
    EnsureDirectory /opt/rustserver
    EnsureDirectory /etc/rustserver
    EnsureDirectory /var/lib/rustserver
    Log SUC 'RustServer base directories are ready'
}

# Create a missing directory without changing existing data.
EnsureDirectory() {
    local path="$1"
    [[ "$(dirname -- "$path")" == "$(realpath -e -- "$(dirname -- "$path")")" ]] ||
        { Log ERR "Unsafe directory parent: $path"; return 1; }
    if [[ -e "$path" || -L "$path" ]]; then
        if [[ ! -d "$path" || -L "$path" ]]; then
            Log ERR "Not a regular directory: $path"
            return 1
        fi
        bash "$step_dir/../../common/ensure-metadata.sh" directory "$path" root root 0755
        Log NTC "Preserving existing directory: $path"
        return
    fi

    Log INF "Creating $path"
    install -d -o root -g root -m 0755 -- "$path"
    Log SUC "Created $path"
}

Main "$@"
