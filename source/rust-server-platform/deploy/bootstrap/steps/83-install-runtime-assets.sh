#!/usr/bin/env bash
# Install the Docker Compose definitions and scripts used by Control.
set -Eeuo pipefail

step_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)"
source "$step_dir/../../common/logging.sh"

runtime_root=/opt/rustserver/runtime

# Prepare the three Compose projects without changing existing directories.
Main() {
    EnsureRuntimeDirectories
    InstallRuntimeAssets
    ValidateRuntimeAssets
    Log SUC 'Docker Compose runtime assets are ready'
}

# Create only missing root-managed runtime directories.
EnsureRuntimeDirectories() {
    local directory
    for directory in "$runtime_root" \
        "$runtime_root/rust-server" "$runtime_root/rust-server/scripts" \
        "$runtime_root/steamcmd" "$runtime_root/steamcmd/scripts" \
        "$runtime_root/oxide" "$runtime_root/oxide/scripts"; do
        [[ "$(dirname -- "$directory")" == "$(realpath -e -- "$(dirname -- "$directory")")" ]] ||
            { Log ERR "Unsafe runtime directory parent: $directory"; return 1; }
        if [[ -e "$directory" || -L "$directory" ]]; then
            [[ -d "$directory" && ! -L "$directory" ]] ||
                { Log ERR "Conflicting runtime directory: $directory"; return 1; }
            bash "$step_dir/../../common/ensure-metadata.sh" directory "$directory" root root 0755
        else
            install -d -o root -g root -m 0755 -- "$directory"
        fi
    done
}

# Reapply the six versioned runtime files at their fixed locations.
InstallRuntimeAssets() {
    InstallRuntimeFile rust-server/compose.yml 0644
    InstallRuntimeFile rust-server/scripts/start-rust.sh 0755
    InstallRuntimeFile steamcmd/compose.yml 0644
    InstallRuntimeFile steamcmd/scripts/update-rust.sh 0755
    InstallRuntimeFile oxide/compose.yml 0644
    InstallRuntimeFile oxide/scripts/update-oxide.sh 0755
}

# Atomically reapply a Compose asset with a backup if it has changed.
InstallRuntimeFile() {
    local relative="$1" mode="$2"
    local source_file="$step_dir/../../docker/$relative"
    local target="$runtime_root/$relative"

    [[ -f "$source_file" && ! -L "$source_file" ]] ||
        { Log ERR "Missing runtime source: $relative"; return 1; }

    bash "$step_dir/../../common/install-config.sh" \
        "$source_file" "$target" root root "$mode"
    Log INF "Installed runtime asset: $relative"
}

# Verify that Compose mounts each script beside its own compose.yml.
ValidateRuntimeAssets() {
    grep -Fqx -- '      - "./scripts/start-rust.sh:/scripts/start-rust.sh:ro"' \
        "$runtime_root/rust-server/compose.yml" ||
        { Log ERR 'Rust Compose script mount is missing'; return 1; }
    grep -Fqx -- '      - "./scripts/update-rust.sh:/scripts/update-rust.sh:ro"' \
        "$runtime_root/steamcmd/compose.yml" ||
        { Log ERR 'SteamCMD Compose script mount is missing'; return 1; }
    grep -Fqx -- '      - steamcmd-install:/home/steam/steamcmd' \
        "$runtime_root/steamcmd/compose.yml" ||
        { Log ERR 'SteamCMD persistent installation mount is missing'; return 1; }
    grep -Fqx -- '      - steamcmd-state:/home/steam/Steam' \
        "$runtime_root/steamcmd/compose.yml" ||
        { Log ERR 'SteamCMD persistent user state mount is missing'; return 1; }
    grep -Fqx -- '      - "./scripts/update-oxide.sh:/scripts/update-oxide.sh:ro"' \
        "$runtime_root/oxide/compose.yml" ||
        { Log ERR 'Oxide Compose script mount is missing'; return 1; }
}

Main "$@"
