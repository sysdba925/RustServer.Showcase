#!/usr/bin/env bash
# Register application units without starting or enabling applications.
set -Eeuo pipefail

step_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)"
source "$step_dir/../../common/logging.sh"

# Validate the persistent files needed before registering application services.
Main() {
    ValidateConfiguration
    InstallUnits
    InstallPluginsCredentialDropin
    systemctl daemon-reload
    Log SUC 'Application services registered (not started or enabled)'
}

# Require the expected environment and secret files with safe permissions.
ValidateConfiguration() {
    local required
    for required in topology.env rust-server.env rustserver-identity.env auth.env rcon-password release-apply.env release-apply-github-token protected-paths.json; do
        [[ -f "/etc/rustserver/$required" && ! -L "/etc/rustserver/$required" ]] ||
            { Log ERR "Missing configuration: $required"; return 1; }
    done
    bash "$step_dir/../../common/ensure-metadata.sh" file /etc/rustserver/auth.env root rustserver-auth 0640
    bash "$step_dir/../../common/ensure-metadata.sh" file /etc/rustserver/rcon-password root rustserver 0640
    bash "$step_dir/../../common/ensure-metadata.sh" file /etc/rustserver/rustserver-identity.env root root 0644
    [[ "$(cat /etc/rustserver/rustserver-identity.env)" == "RUSTSERVER_GID=$(id -g rustserver)" ]] ||
        { Log ERR 'RustServer group ID changed; run host-prepare again'; return 1; }
    bash "$step_dir/../../common/ensure-metadata.sh" file /etc/rustserver/topology.env root root 0644
    bash "$step_dir/../../common/ensure-metadata.sh" file /etc/rustserver/rust-server.env root root 0644
    ValidateReleaseApplyConfiguration
    EnsurePluginsCredential
}

# Require the previous Release Apply SSM settings without allowing root overrides.
ValidateReleaseApplyConfiguration() {
    local settings=/etc/rustserver/release-apply.env
    local repository
    [[ -s "$settings" && -s /etc/rustserver/release-apply-github-token ]] ||
        { Log ERR 'Unsafe Release Apply configuration or credential'; return 1; }
    bash "$step_dir/../../common/ensure-metadata.sh" file "$settings" root root 0644
    bash "$step_dir/../../common/ensure-metadata.sh" file /etc/rustserver/release-apply-github-token root root 0600
    bash "$step_dir/../../common/ensure-metadata.sh" file /etc/rustserver/protected-paths.json root rustserver 0640
    repository="$(sed -n 's/\r$//; s/^RUSTSERVER_RELEASE_APPLY_REPOSITORY=//p' "$settings")"
    [[ "$repository" =~ ^[A-Za-z0-9._-]+/[A-Za-z0-9._-]+$ ]] ||
        { Log ERR 'Missing or invalid Release Apply repository'; return 1; }
    if grep -Eq '^RUSTSERVER_RELEASE_APPLY_(RUNTIME_ROOT|CACHE_ROOT|WORKSPACE_ROOT|STATE_ROOT|TOKEN_FILE|PROTECTED_PATHS_FILE)=' "$settings"; then
        Log ERR 'Release Apply runtime, credential and Protected Paths locations are managed by Bootstrap'
        return 1
    fi
}

# Keep a separate Plugins credential; a dedicated value delivered by the
# operator is authoritative. A missing first-install file may use the Updater
# token value, but later Bootstrap runs never replace an existing Plugins file.
EnsurePluginsCredential() {
    local token=/etc/rustserver/plugins-github-token
    local updater=/etc/rustserver/updater-github-token

    if [[ -e "$token" || -L "$token" ]]; then
        [[ -f "$token" && ! -L "$token" && -s "$token" ]] ||
            { Log ERR 'Existing Plugins GitHub token is unsafe'; return 1; }
    else
        [[ -f "$updater" && ! -L "$updater" && -s "$updater" ]] ||
            { Log ERR 'Plugins GitHub token missing and Updater token unavailable'; return 1; }
        bash "$step_dir/../../common/ensure-metadata.sh" file "$updater" root root 0600
        bash "$step_dir/../../common/install-config.sh" \
            "$updater" "$token" root root 0600 preserve
        Log WRN 'Plugins credential copied from Updater; verify source repository permissions'
    fi

    bash "$step_dir/../../common/ensure-metadata.sh" file "$token" root root 0600
}

# Reapply the six reviewed unit files without enabling or starting services.
InstallUnits() {
    local unit source_file target
    for unit in rustserver-auth rustserver-control rustserver-rcon-grpc \
        rustserver-versions rustserver-plugins rustserver-snapshots; do
        source_file="$step_dir/../../systemd/$unit.service"
        target="/etc/systemd/system/$unit.service"
        [[ -f "$source_file" && ! -L "$source_file" ]] ||
            { Log ERR "Missing service unit: $unit"; return 1; }
        bash "$step_dir/../../common/install-config.sh" \
            "$source_file" "$target" root root 0644
        Log SUC "Registered $unit.service"
    done
}

# Map only systemd's private credential copy into the Plugins process.
InstallPluginsCredentialDropin() (
    local directory=/etc/systemd/system/rustserver-plugins.service.d
    local destination="$directory/credentials.conf"
    local payload

    if [[ -e "$directory" || -L "$directory" ]]; then
        bash "$step_dir/../../common/ensure-metadata.sh" directory "$directory" root root 0755
    else
        install -d -m 0755 -o root -g root -- "$directory"
    fi

    payload="$(mktemp)"
    trap 'rm -f -- "$payload"' EXIT
    printf '%s\n' \
        '[Service]' \
        'LoadCredential=github-token:/etc/rustserver/plugins-github-token' \
        'Environment=RUSTSERVER_PLUGINS_GITHUB_TOKEN_FILE=%d/github-token' \
        > "$payload"
    bash "$step_dir/../../common/install-config.sh" \
        "$payload" "$destination" root root 0644
)

Main "$@"
