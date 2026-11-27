#!/usr/bin/env bash
set -Eeuo pipefail
helper_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)"
source "$helper_dir/logging.sh"

# Repair one managed object without following links or changing its contents.
Main() {
    [[ $# == 5 && ( "$1" == file || "$1" == directory ) ]] || {
        Log ERR 'Usage: ensure-metadata.sh file|directory PATH OWNER GROUP MODE'; return 2;
    }
    local kind="$1" path="$2" owner="$3" group="$4" mode="$5" parent
    parent="$(dirname -- "$path")"
    [[ "$path" == /* && "$parent" == "$(realpath -e -- "$parent")" && ! -L "$path" ]] || {
        Log ERR "Unsafe managed path: $path"; return 1;
    }
    if [[ "$kind" == directory ]]; then
        [[ -d "$path" ]] || { Log ERR "Not a directory: $path"; return 1; }
    else
        [[ -f "$path" && "$(stat -c '%h' -- "$path")" == 1 ]] || {
            Log ERR "Not a regular unlinked file: $path"; return 1;
        }
    fi
    chown "$owner:$group" -- "$path"
    setfacl -b -- "$path"
    if [[ "$kind" == directory ]]; then setfacl -k -- "$path"; fi
    chmod "$mode" -- "$path"
}

Main "$@"
