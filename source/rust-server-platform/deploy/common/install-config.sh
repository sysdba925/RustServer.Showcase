#!/usr/bin/env bash
set -euo pipefail

# Atomically reapply a Bootstrap-owned configuration and back up differences.
Main() {
    (( $# == 5 || $# == 6 )) || { echo 'Usage: install-config.sh SOURCE TARGET OWNER GROUP MODE [preserve]' >&2; return 2; }

    local source_file="$1" target="$2" owner="$3" group="$4" mode="$5"
    local directory temporary backup policy="${6:-managed}" helper
    [[ "$policy" == managed || "$policy" == preserve ]] || return 2
    helper="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)/ensure-metadata.sh"

    [[ -f "$source_file" && ! -L "$source_file" ]] ||
        { echo 'Configuration source is not a regular file' >&2; return 1; }

    directory="$(dirname -- "$target")"
    [[ -d "$directory" && "$directory" == "$(realpath -e -- "$directory")" ]] ||
        { echo 'Configuration parent directory is missing or unsafe' >&2; return 1; }

    if [[ -e "$target" || -L "$target" ]]; then
        [[ -f "$target" && ! -L "$target" ]] ||
            { echo 'Existing configuration is not a regular file' >&2; return 1; }
        [[ "$(stat -c '%h' -- "$target")" == 1 ]] ||
            { echo 'Existing configuration is hard-linked' >&2; return 1; }
        if [[ "$policy" == preserve ]]; then
            bash "$helper" file "$target" "$owner" "$group" "$mode"
            return
        fi
        if ! cmp -s -- "$source_file" "$target" ||
           [[ "$(stat -c '%U:%G:%a' -- "$target")" != "$owner:$group:${mode#0}" ]]; then
            backup="$(mktemp "$directory/.${target##*/}.bootstrap-backup.XXXXXXXX")"
            if ! cp -- "$target" "$backup"; then
                rm -f -- "$backup"
                echo 'Failed to back up existing configuration' >&2
                return 1
            fi
        fi
    fi

    temporary="$(mktemp "$directory/.rustserver-config.XXXXXXXX")"
    if ! install -o "$owner" -g "$group" -m "$mode" -- "$source_file" "$temporary" ||
       ! setfacl -b -- "$temporary" ||
       ! chmod "$mode" -- "$temporary" ||
       ! mv -Tf -- "$temporary" "$target"; then
        rm -f -- "$temporary"
        echo 'Failed to install configuration' >&2
        return 1
    fi
}

Main "$@"
