#!/usr/bin/env bash
set -euo pipefail

# Report an error and stop, without printing a partial registry.
Fail() {
    printf 'Application registry: %s\n' "$*" >&2
    exit 1
}

# Choose the configuration directory and require defaults.ini.
# Create a temporary workspace that is removed when the script exits.
Initialize() {
    if (( $# > 1 )); then
        Fail 'Usage: generate-applications.sh [config-directory]'
    fi

    local script_dir
    script_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)" ||
        Fail 'Cannot locate generator directory'
    config_dir="${1:-"$script_dir/../config"}"

    [[ -f "$config_dir/defaults.ini" && ! -L "$config_dir/defaults.ini" ]] ||
        Fail 'Missing defaults.ini'

    work_dir="$(mktemp -d)" || Fail 'Cannot create temporary directory'
    trap 'rm -rf -- "$work_dir"' EXIT
}

# Find application.ini directly inside application directories.
# Sort paths for repeatable output; fail if discovery is incomplete.
Discover() {
    if ! find "$config_dir" -mindepth 2 -maxdepth 2 \
        -type f -name application.ini -print0 | LC_ALL=C sort -z > "$work_dir/files"; then
        Fail 'Could not discover application.ini files'
    fi

    mapfile -d '' -t applications < "$work_dir/files" ||
        Fail 'Cannot read application list'
    (( ${#applications[@]} > 0 )) || Fail 'No applications found'
}

# Copy defaults and each application descriptor without parsing them.
# Build in a temporary file so read errors never expose partial output.
Generate() {
    local file
    local output="$work_dir/applications.ini"

    cat -- "$config_dir/defaults.ini" > "$output" ||
        Fail 'Cannot read defaults.ini'

    for file in "${applications[@]}"; do
        printf '\n' >> "$output" || Fail 'Cannot write registry'
        cat -- "$file" >> "$output" || Fail "Cannot read $file"
    done
}

# Print the complete registry only after generation succeeds.
Output() {
    cat -- "$work_dir/applications.ini" || Fail 'Cannot output registry'
}

declare -a applications=()

Initialize "$@"
Discover
Generate
Output
