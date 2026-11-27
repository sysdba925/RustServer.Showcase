#!/usr/bin/env bash
# Register only verified, bundled Updater systemd resources.
set -Eeuo pipefail

step_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)"
source "$step_dir/../../common/logging.sh"

# Set up and start Updater and its supporting services.
Main() {
    [[ $# == 0 || ( $# == 1 && "$1" == refresh ) ]] ||
        { Log ERR 'Unexpected Updater configuration mode'; return 2; }
    local mode="${1:-initial}"
    Log INF 'Configuring Updater service and Deployment Executor'
    RequireCredential
    EnsureServiceAccount
    EnsureStateDirectories
    InstallUnits
    InstallCredentialDropin
    systemctl daemon-reload
    if [[ "$mode" == refresh ]]; then
        Log SUC 'Updater systemd resources refreshed without restarting services'
        return
    fi
    systemctl enable --now rustserver-updater-executor.socket
    systemctl start rustserver-updater-recovery.service
    systemctl enable --now rustserver-updater.service
    Log SUC 'Updater systemd services started'
}

# Check that Updater has its GitHub access token.
RequireCredential() {
    local token=/etc/rustserver/updater-github-token
    [[ -f "$token" && ! -L "$token" && -s "$token" ]] ||
        { Log ERR 'Updater GitHub token missing or unsafe'; return 1; }
    bash "$step_dir/../../common/ensure-metadata.sh" file "$token" root root 0600
}

# Prepare the dedicated account for Updater.
EnsureServiceAccount() {
    getent group rustserver-updater >/dev/null || groupadd --system rustserver-updater
    [[ "$(getent group rustserver-updater | cut -d: -f3)" != 0 ]] ||
        { Log ERR 'Refusing root group for Updater'; return 1; }
    if ! getent passwd rustserver-updater >/dev/null; then
        useradd --system --gid rustserver-updater \
            --home-dir /var/lib/rustserver/updater \
            --shell /usr/sbin/nologin rustserver-updater
    fi
    [[ "$(id -u rustserver-updater)" != 0 ]] ||
        { Log ERR 'Refusing root identity for Updater'; return 1; }
    if [[ "$(id -gn rustserver-updater)" != rustserver-updater ]]; then
        usermod -g rustserver-updater rustserver-updater
    fi
    local account
    account="$(getent passwd rustserver-updater)"
    if [[ "$(cut -d: -f6 <<< "$account")" != /var/lib/rustserver/updater ||
          "$(cut -d: -f7 <<< "$account")" != /usr/sbin/nologin ]]; then
        usermod --home /var/lib/rustserver/updater --shell /usr/sbin/nologin rustserver-updater
    fi
}

# Prepare the directories that keep Updater data.
EnsureStateDirectories() {
    local path
    for path in \
        /var/lib/rustserver/updater \
        /var/lib/rustserver/updater/operations \
        /var/lib/rustserver/updater/staging \
        /var/lib/rustserver/updater/deployment-requests; do
        if [[ -e "$path" || -L "$path" ]]; then
            [[ -d "$path" && ! -L "$path" ]] ||
                { Log ERR "Unsafe state directory $path"; return 1; }
            bash "$step_dir/../../common/ensure-metadata.sh" directory "$path" rustserver-updater rustserver-updater 0750
        else
            install -d -m 0750 -o rustserver-updater \
                -g rustserver-updater "$path"
        fi
    done
    path=/var/lib/rustserver/updater/deployments
    if [[ -e "$path" || -L "$path" ]]; then
        [[ -d "$path" && ! -L "$path" ]] ||
            { Log ERR 'Unsafe executor state directory'; return 1; }
        bash "$step_dir/../../common/ensure-metadata.sh" directory "$path" root rustserver-updater 0750
    else
        install -d -m 0750 -o root -g rustserver-updater "$path"
    fi
}

# Reapply verified Updater units from the installed release.
InstallUnits() {
    local src=/opt/rustserver/updater/current/systemd
    local name destination
    for name in \
        rustserver-updater.service \
        rustserver-updater-executor.socket \
        rustserver-updater-executor@.service \
        rustserver-updater-recovery.service; do
        destination="/etc/systemd/system/$name"
        bash "$step_dir/../../common/install-config.sh" \
            "$src/$name" "$destination" root root 0644
    done
}

# Provide the GitHub token to the Updater service.
InstallCredentialDropin() {
    local directory=/etc/systemd/system/rustserver-updater.service.d
    local destination="$directory/credentials.conf"
    local payload
    if [[ -e "$directory" || -L "$directory" ]]; then
        bash "$step_dir/../../common/ensure-metadata.sh" directory "$directory" root root 0755
    else
        install -d -m 0755 -o root -g root "$directory"
    fi
    payload="$(mktemp)"
    trap 'rm -f -- "$payload"' RETURN
    printf '%s\n' \
        '[Unit]' \
        'Requires=rustserver-updater-recovery.service' \
        'After=rustserver-updater-recovery.service' \
        '[Service]' \
        'LoadCredential=github-token:/etc/rustserver/updater-github-token' \
        'Environment=RUSTSERVER_UPDATER_GITHUB_TOKEN_FILE=%d/github-token' \
        > "$payload"
    bash "$step_dir/../../common/install-config.sh" \
        "$payload" "$destination" root root 0644
    trap - RETURN
    rm -f -- "$payload"
}

Main "$@"
