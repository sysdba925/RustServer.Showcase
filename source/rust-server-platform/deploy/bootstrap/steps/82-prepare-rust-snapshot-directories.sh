#!/usr/bin/env bash
# Prepare empty Rust directories used by the Snapshots service.
set -Eeuo pipefail

step_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)"
source "$step_dir/../../common/logging.sh"

# Read Rust settings and create only the missing snapshot source directories.
Main() {
    ReadRustSettings
    EnsureRustSnapshotDirectories
    EnsureReleaseApplyRuntimeAccess
    Log SUC 'Rust snapshot source directories are ready'
    EnsureSnapshotsConfiguration
}

# Read the two required ENV values as data and reject unsafe paths.
ReadRustSettings() {
    local config=/etc/rustserver/rust-server.env
    [[ -f "$config" && ! -L "$config" ]] ||
        { Log ERR 'Rust ENV configuration is missing or unsafe'; return 1; }

    rust_path="$(sed -n 's/^RUST_SERVER_PATH=//p' "$config")"
    rust_identity="$(sed -n 's/^RUST_SERVER_IDENTITY=//p' "$config")"
    [[ "$rust_path" == /srv/rust/* &&
       "$rust_path" =~ ^(/[A-Za-z0-9_-][A-Za-z0-9_.-]*){2,}$ &&
       "$rust_path" == "$(realpath -m -- "$rust_path")" ]] ||
        { Log ERR 'RUST_SERVER_PATH must be a canonical directory below /srv/rust'; return 1; }
    [[ "$rust_identity" =~ ^[A-Za-z0-9_-]+$ ]] ||
        { Log ERR 'RUST_SERVER_IDENTITY contains invalid characters'; return 1; }
    getent passwd rustserver >/dev/null ||
        { Log ERR 'RustServer service user is missing'; return 1; }
}

# Preserve existing directories and create missing paths for the service user.
EnsureRustSnapshotDirectories() {
    local path='' name directory
    local -a parts
    IFS=/ read -r -a parts <<< "${rust_path#/}"

    # Missing ancestors stay root-owned; migrate only the configured game root.
    for name in "${parts[@]}"; do
        path+="/$name"
        if [[ -e "$path" || -L "$path" ]]; then
            [[ -d "$path" && ! -L "$path" ]] ||
                { Log ERR "Rust path is not a regular directory: $path"; return 1; }
        elif [[ "$path" == "$rust_path" ]]; then
            install -d -m 0755 -o rustserver -g rustserver -- "$path"
        else
            install -d -m 0755 -o root -g root -- "$path"
        fi
    done

    for directory in "$rust_path/server" "$rust_path/server/$rust_identity" \
        "$rust_path/oxide" "$rust_path/oxide/data" "$rust_path/oxide/config" \
        "$rust_path/oxide/plugins" "$rust_path/oxide/lang"; do
        if [[ -e "$directory" || -L "$directory" ]]; then
            [[ -d "$directory" && ! -L "$directory" ]] ||
                { Log ERR "Rust path is not a regular directory: $directory"; return 1; }
        else
            install -d -m 0755 -o rustserver -g rustserver -- "$directory"
            Log INF "Created Rust snapshot directory: $directory"
        fi
    done
}

# Migrate the game tree and retain access for the unchanged Steam container.
EnsureReleaseApplyRuntimeAccess() {
    bash "$step_dir/../../common/migrate-service-data.sh" runtime "$rust_path"
}

# Create the Snapshots CLI configuration from existing ENV data without overwriting it.
EnsureSnapshotsConfiguration() (
    local topology=/etc/rustserver/topology.env
    local target=/etc/rustserver/snapshots.env
    local candidate key line
    [[ -f "$topology" && ! -L "$topology" ]] ||
        { Log ERR 'Snapshots topology configuration is missing or unsafe'; return 1; }

    candidate="$(mktemp)"
    trap 'rm -f -- "$candidate"' EXIT

    for key in RUSTSERVER_SNAPSHOTS_URL RUSTSERVER_SNAPSHOTS_BIND_HOST \
        RUSTSERVER_CONTROL_URL; do
        line="$(grep "^$key=" "$topology")" ||
            { Log ERR "Missing $key in topology.env"; return 1; }
        [[ "$line" != *$'\n'* && "$line" =~ ^[A-Z0-9_]+=[^[:space:]]+$ ]] ||
            { Log ERR "Invalid or duplicate $key in topology.env"; return 1; }
        printf '%s\n' "$line" >> "$candidate"
    done

    printf '%s\n' \
        "SNAPSHOTS__SERVERIDENTITYPATH=$rust_path/server/$rust_identity" \
        "SNAPSHOTS__OXIDEDATAPATH=$rust_path/oxide/data" \
        "SNAPSHOTS__OXIDECONFIGPATH=$rust_path/oxide/config" \
        "SNAPSHOTS__OXIDEPLUGINSPATH=$rust_path/oxide/plugins" \
        "SNAPSHOTS__OXIDELANGPATH=$rust_path/oxide/lang" \
        'SNAPSHOTS__STORAGEPATH=/var/lib/rustserver/snapshots' >> "$candidate"

    bash "$step_dir/../../common/install-config.sh" \
        "$candidate" "$target" root rustserver 0640 preserve
    Log SUC 'Snapshots configuration is available'
)

Main "$@"
