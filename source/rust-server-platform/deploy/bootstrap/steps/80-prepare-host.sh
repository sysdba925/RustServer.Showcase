#!/usr/bin/env bash
# Prepare service accounts, private state and the shared RCON password.
set -Eeuo pipefail

step_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)"
source "$step_dir/../../common/logging.sh"

# Prepare host resources without enabling or starting application services.
Main() {
    local name
    EnsureServiceUser rustserver
    EnsureNetworkAccessGroup
    # The existing Auth configuration remains root-owned with its legacy group.
    getent group rustserver-auth >/dev/null || groupadd --system rustserver-auth
    for name in auth control rcon versions plugins snapshots; do
        EnsureStateDirectory "/var/lib/rustserver/$name" rustserver
    done
    getent group docker >/dev/null || { Log ERR 'Docker group is missing'; return 1; }
    if [[ " $(id -nG rustserver) " != *' docker '* ]]; then
        usermod -aG docker rustserver
    fi
    EnsureReleaseApplyDirectories
    EnsureProtectedPathsConfiguration
    EnsureTlsDirectory
    EnsureRconPassword
    EnsureRustServerIdentity
    Log SUC 'Application users, state directories and RCON secret are ready'
}

# Create a restricted system account or preserve its existing identity.
EnsureServiceUser() {
    local user="$1"
    if ! getent group "$user" >/dev/null; then
        groupadd --system "$user"
    fi
    [[ "$(getent group "$user" | cut -d: -f3)" != 0 ]] ||
        { Log ERR "Refusing root group for $user"; return 1; }
    if ! getent passwd "$user" >/dev/null; then
        useradd --system --gid "$user" --home-dir /nonexistent \
            --no-create-home --shell /usr/sbin/nologin "$user"
    fi
    [[ "$(id -u "$user")" != 0 ]] ||
        { Log ERR "Refusing root identity for $user"; return 1; }
    if [[ "$(id -gn "$user")" != "$user" ]]; then
        usermod -g "$user" "$user"
    fi
    local account
    account="$(getent passwd "$user")"
    if [[ "$(cut -d: -f6 <<< "$account")" != /nonexistent ||
          "$(cut -d: -f7 <<< "$account")" != /usr/sbin/nologin ]]; then
        usermod --home /nonexistent --shell /usr/sbin/nologin "$user"
    fi
}

# The root NetworkAccess helper uses this group for its private Unix socket.
# Control runs as rustserver and needs supplementary membership to use it.
EnsureNetworkAccessGroup() {
    getent group rustserver-control >/dev/null || groupadd --system rustserver-control
    [[ "$(getent group rustserver-control | cut -d: -f3)" != 0 ]] ||
        { Log ERR 'Refusing root group for NetworkAccess helper'; return 1; }
    if [[ " $(id -nG rustserver) " != *' rustserver-control '* ]]; then
        usermod -aG rustserver-control rustserver
    fi
}

# Create an application-owned private state directory without replacing data.
EnsureStateDirectory() {
    local path="$1" user="$2"
    [[ "$(dirname -- "$path")" == "$(realpath -e -- "$(dirname -- "$path")")" ]] ||
        { Log ERR "Unsafe state directory parent: $path"; return 1; }
    if [[ -e "$path" || -L "$path" ]]; then
        [[ -d "$path" && ! -L "$path" ]] ||
            { Log ERR "Conflicting state directory: $path"; return 1; }
        bash "$step_dir/../../common/migrate-service-data.sh" state "$path"
        chmod 0700 -- "$path"
    else
        install -d -o "$user" -g "$user" -m 0700 -- "$path"
    fi
}

# Prepare Control Release Apply state, cache and workspace without overwriting data.
EnsureReleaseApplyDirectories() {
    local directory
    if [[ -e /var/cache/rustserver || -L /var/cache/rustserver ]]; then
        [[ -d /var/cache/rustserver && ! -L /var/cache/rustserver ]] ||
            { Log ERR 'Conflicting Release Apply cache parent'; return 1; }
        bash "$step_dir/../../common/ensure-metadata.sh" directory /var/cache/rustserver root root 0755
    else
        install -d -o root -g root -m 0755 /var/cache/rustserver
    fi

    for directory in /var/cache/rustserver/release-apply \
        /var/lib/rustserver/control/release-apply \
        /var/lib/rustserver/control/release-apply/workspace \
        /var/lib/rustserver/control/release-apply/state; do
        EnsureStateDirectory "$directory" rustserver
    done
}

# Install a safe initial policy, never overwriting operator-maintained rules.
EnsureProtectedPathsConfiguration() {
    local source_file="$step_dir/../../config/protected-paths.json"
    local target=/etc/rustserver/protected-paths.json
    [[ -f "$source_file" && ! -L "$source_file" ]] ||
        { Log ERR 'Protected Paths template is missing'; return 1; }
    bash "$step_dir/../../common/install-config.sh" \
        "$source_file" "$target" root rustserver 0640 preserve
    Log INF 'Protected Paths configuration installed or preserved'
}

# Prepare the private directory for development TLS files delivered from SSM.
EnsureTlsDirectory() {
    local directory=/etc/rustserver/tls
    if [[ -e "$directory" || -L "$directory" ]]; then
        [[ -d "$directory" && ! -L "$directory" ]] ||
            { Log ERR 'Conflicting TLS directory'; return 1; }
        bash "$step_dir/../../common/ensure-metadata.sh" directory "$directory" root root 0750
    else
        install -d -m 0750 -o root -g root -- "$directory"
    fi
}

# Reuse a secure password file or create it once without exposing the value.
EnsureRconPassword() (
    local target=/etc/rustserver/rcon-password
    if [[ -e "$target" || -L "$target" ]]; then
        [[ -f "$target" && ! -L "$target" && -s "$target" ]] ||
            { Log ERR 'Existing RCON password file is unsafe'; return 1; }
        bash "$step_dir/../../common/ensure-metadata.sh" file "$target" root rustserver 0640
        return 0
    fi
    local temporary
    temporary="$(mktemp)"
    trap 'rm -f -- "$temporary"' EXIT
    od -An -tx1 -N32 /dev/urandom | tr -d ' \n' > "$temporary"
    printf '\n' >> "$temporary"
    bash "$step_dir/../../common/install-config.sh" \
        "$temporary" "$target" root rustserver 0640
    Log SUC 'Created persistent RCON password (value hidden)'
)

# Supply Compose with the actual host group ID without reserving a numeric ID.
EnsureRustServerIdentity() (
    local gid temporary
    gid="$(id -g rustserver)"
    [[ "$gid" =~ ^[1-9][0-9]*$ ]] || { Log ERR 'Invalid RustServer group ID'; return 1; }
    temporary="$(mktemp)"
    trap 'rm -f -- "$temporary"' EXIT
    printf 'RUSTSERVER_GID=%s\n' "$gid" > "$temporary"
    bash "$step_dir/../../common/install-config.sh" \
        "$temporary" /etc/rustserver/rustserver-identity.env root root 0644
)

Main "$@"
