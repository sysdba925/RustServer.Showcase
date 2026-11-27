#!/usr/bin/env bash
# Reapply Platform-managed Updater settings and registry.
set -Eeuo pipefail

step_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)"
deploy_dir="$step_dir/../.."
source "$deploy_dir/common/logging.sh"

# Prepare the configuration Updater needs to start.
Main() {
    Log INF 'Preparing persistent Updater configuration'
    work_dir="$(mktemp -d)"
    trap 'rm -rf -- "$work_dir"' EXIT
    EnsureConfigFile
    EnsureChannel "${1:-}"
    EnsureRegistry
    Log SUC 'Updater configuration is available'
}

# Reconcile the three Platform-owned security settings, preserving other values.
EnsureConfigFile() {
    local payload existing=/etc/rustserver/updater.env
    payload="$work_dir/updater.env"
    if [[ -e "$existing" || -L "$existing" ]]; then
        bash "$deploy_dir/common/ensure-metadata.sh" file "$existing" root root 0644
        awk '
            BEGIN {
                values["RUSTSERVER_UPDATER_BIND_ADDRESS"] = "127.0.0.1"
                values["RUSTSERVER_UPDATER_PORT"] = "8080"
                values["APPLICATIONREGISTRY__STORAGEPATH"] = "/etc/rustserver/updater-applications.ini"
            }
            {
                key = $0; sub(/=.*/, "", key)
                if (key in values) {
                    if (!seen[key]++) print key "=" values[key]
                } else print
            }
            END {
                if (!seen["RUSTSERVER_UPDATER_BIND_ADDRESS"]) print "RUSTSERVER_UPDATER_BIND_ADDRESS=" values["RUSTSERVER_UPDATER_BIND_ADDRESS"]
                if (!seen["RUSTSERVER_UPDATER_PORT"]) print "RUSTSERVER_UPDATER_PORT=" values["RUSTSERVER_UPDATER_PORT"]
                if (!seen["APPLICATIONREGISTRY__STORAGEPATH"]) print "APPLICATIONREGISTRY__STORAGEPATH=" values["APPLICATIONREGISTRY__STORAGEPATH"]
            }
        ' "$existing" > "$payload"
    else
        printf '%s\n' \
            'RUSTSERVER_UPDATER_BIND_ADDRESS=127.0.0.1' \
            'RUSTSERVER_UPDATER_PORT=8080' \
            'APPLICATIONREGISTRY__STORAGEPATH=/etc/rustserver/updater-applications.ini' \
            > "$payload"
    fi
    bash "$deploy_dir/common/install-config.sh" \
        "$payload" "$existing" root root 0644

    [[ -f /etc/rustserver/updater.env && ! -L /etc/rustserver/updater.env ]] ||
        { Log ERR 'Invalid updater.env'; return 1; }
    [[ "$(stat -c '%U:%G:%a' /etc/rustserver/updater.env)" == root:root:644 ]] ||
        { Log ERR 'Unsafe updater.env permissions'; return 1; }
    grep -qx 'APPLICATIONREGISTRY__STORAGEPATH=/etc/rustserver/updater-applications.ini' \
        /etc/rustserver/updater.env ||
        { Log ERR 'Updater registry path conflicts with Platform'; return 1; }
}

# Set or preserve the selected release channel.
EnsureChannel() {
    local selected="${1:-}"
    [[ -z "$selected" || "$selected" == Development ||
       "$selected" == Production ]] ||
        { Log ERR 'Invalid requested release channel'; return 1; }
    local payload
    payload="$work_dir/channel"
    if [[ -z "$selected" && -f /etc/rustserver/updater-release-channel &&
          ! -L /etc/rustserver/updater-release-channel ]]; then
        selected="$(cat /etc/rustserver/updater-release-channel)"
        [[ "$selected" == Development || "$selected" == Production ]] ||
            { Log ERR 'Invalid existing Updater release channel'; return 1; }
    fi
    printf '%s\n' "${selected:-Development}" > "$payload"
    bash "$deploy_dir/common/install-config.sh" \
        "$payload" /etc/rustserver/updater-release-channel root root 0644


    local channel
    [[ -f /etc/rustserver/updater-release-channel &&
       ! -L /etc/rustserver/updater-release-channel ]] ||
        { Log ERR 'Unsafe release channel file'; return 1; }
    [[ "$(stat -c '%U:%G:%a' /etc/rustserver/updater-release-channel)" == root:root:644 ]] ||
        { Log ERR 'Unsafe release channel permissions'; return 1; }
    channel="$(cat /etc/rustserver/updater-release-channel)"
    [[ "$channel" == Development || "$channel" == Production ]] ||
        { Log ERR 'Unsupported Updater channel'; return 1; }
}

# Reapply the Platform-owned application registry.
EnsureRegistry() {
    local payload
    payload="$work_dir/applications.ini"
    bash "$deploy_dir/common/generate-applications.sh" \
        "$deploy_dir/config" > "$payload"
    bash "$deploy_dir/common/install-config.sh" \
        "$payload" /etc/rustserver/updater-applications.ini root root 0644

    [[ -s /etc/rustserver/updater-applications.ini &&
       ! -L /etc/rustserver/updater-applications.ini ]] ||
        { Log ERR 'Invalid Updater registry'; return 1; }
    [[ "$(stat -c '%U:%G:%a' /etc/rustserver/updater-applications.ini)" == root:root:644 ]] ||
        { Log ERR 'Unsafe Updater registry permissions'; return 1; }
}

Main "$@"
