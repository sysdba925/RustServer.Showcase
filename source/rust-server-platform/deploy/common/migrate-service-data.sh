#!/usr/bin/env bash
set -Eeuo pipefail

# Change only the explicitly supplied data tree; never follow symbolic links.
Main() {
    [[ $# == 2 && ( "$1" == state || "$1" == runtime ) ]] || return 2
    local kind="$1" path="$2" entry
    [[ -d "$path" && ! -L "$path" && "$path" == "$(realpath -e -- "$path")" ]] || {
        echo "Unsafe data directory: $path" >&2; return 1;
    }
    # A hard link could otherwise change metadata on a file outside this tree.
    entry="$(find -P "$path" -xdev -type f -links +1 -print -quit)"
    [[ -z "$entry" ]] || { echo "Hard-linked data file requires inspection: $entry" >&2; return 1; }
    while IFS= read -r -d '' entry; do
        if [[ "$entry" != "$path" ]] && mountpoint -q -- "$entry"; then
            echo "Nested mount requires inspection: $entry" >&2; return 1
        fi
    done < <(find -P "$path" -xdev -type d -print0)
    find -P "$path" -xdev ! -type l -exec chown rustserver:rustserver -- {} +
    find -P "$path" -xdev ! -type l -exec setfacl -b -- {} +
    find -P "$path" -xdev -type d -exec setfacl -k -- {} +
    find -P "$path" -xdev -type d -exec chmod u+rwx -- {} +
    find -P "$path" -xdev -type f -exec chmod u+rw -- {} +
    if [[ "$kind" == runtime ]]; then
        # The unchanged Steam image runs as numeric UID 1000 on the host.
        find -P "$path" -xdev ! -type l -exec setfacl -m u:1000:rwX -- {} +
        find -P "$path" -xdev -type d -exec setfacl -m d:u:1000:rwx,d:u:rustserver:rwx -- {} +
    fi
}

Main "$@"
