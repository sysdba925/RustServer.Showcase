#!/usr/bin/env bash
set -Eeuo pipefail

# This test intentionally uses absolute host paths inside a disposable container.
Main() {
    [[ -f /.dockerenv && "${RUSTSERVER_BOOTSTRAP_TEST_CONTAINER:-}" == 1 && $EUID == 0 ]] || {
        echo 'Run only in the disposable Bootstrap test container' >&2; return 1;
    }
    local source_dir stage step
    source_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd -P)"
    stage="$(mktemp -d)"
    cp -a "$source_dir/deploy" "$stage/deploy"
    cp -a "$source_dir/docker" "$stage/deploy/docker"
    # Match the private Installer layout uploaded by Send-InstallerScripts.
    cp -a "$source_dir/config/protected-paths.json" "$stage/deploy/config/protected-paths.json"
    step="$stage/deploy/bootstrap/steps"
    mkdir -p "$stage/bin" /opt/rustserver /etc/rustserver /var/lib/rustserver /var/cache/rustserver /etc/systemd/system
    printf '#!/bin/sh\nexit 0\n' > "$stage/bin/systemctl"
    chmod +x "$stage/bin/systemctl"
    export PATH="$stage/bin:$PATH"
    chmod 0777 /opt/rustserver /etc/rustserver /var/lib/rustserver /var/cache/rustserver
    mkdir -p /var/lib/rustserver/control /var/lib/rustserver/snapshots /srv/rust/server/RustDedicated_Data/Managed
    printf 'control state\n' > /var/lib/rustserver/control/state.json
    printf 'snapshot data\n' > /var/lib/rustserver/snapshots/save
    printf 'rust dll\n' > /srv/rust/server/RustDedicated_Data/Managed/Facepunch.Sqlite.dll
    printf 'existing rcon\n' > /etc/rustserver/rcon-password
    printf 'RUST_SERVER_PATH=/srv/rust/server\nRUST_SERVER_IDENTITY=test\n' > /etc/rustserver/rust-server.env
    printf 'RUSTSERVER_SNAPSHOTS_URL=http://127.0.0.1:1234\nRUSTSERVER_SNAPSHOTS_BIND_HOST=127.0.0.1\nRUSTSERVER_CONTROL_URL=http://127.0.0.1:1235\n' > /etc/rustserver/topology.env
    printf 'individual snapshots settings\n' > /etc/rustserver/snapshots.env
    printf 'auth secret\n' > /etc/rustserver/auth.env
    printf 'RUSTSERVER_RELEASE_APPLY_REPOSITORY=owner/repo\n' > /etc/rustserver/release-apply.env
    printf 'release token\n' > /etc/rustserver/release-apply-github-token
    printf 'updater token\n' > /etc/rustserver/updater-github-token
    [[ ! -e /etc/rustserver/plugins-github-token ]]
    grep -qx 'Source=SSM:/rustserver/secrets/github-plugins-token' \
        "$stage/deploy/config/RustServer.Plugins/custom.ini"
    printf 'RUSTSERVER_UPDATER_BIND_ADDRESS=0.0.0.0\nRUSTSERVER_UPDATER_PORT=9999\nAPPLICATIONREGISTRY__STORAGEPATH=/old/location\nCUSTOM_SETTING=keep\n' > /etc/rustserver/updater.env
    chmod 0666 /etc/rustserver/rcon-password /etc/rustserver/auth.env /etc/rustserver/release-apply-github-token

    bash "$step/30-prepare-directories.sh"
    bash "$step/40-configure-updater.sh"
    grep -qx 'RUSTSERVER_UPDATER_BIND_ADDRESS=127.0.0.1' /etc/rustserver/updater.env
    grep -qx 'RUSTSERVER_UPDATER_PORT=8080' /etc/rustserver/updater.env
    grep -qx 'APPLICATIONREGISTRY__STORAGEPATH=/etc/rustserver/updater-applications.ini' /etc/rustserver/updater.env
    mkdir -p /opt/rustserver/updater/releases/test/{api,executor,systemd}
    ln -s releases/test /opt/rustserver/updater/current
    : > /opt/rustserver/updater/releases/test/api/RustServer.Updater.Launcher.dll
    : > /opt/rustserver/updater/releases/test/executor/RustServer.Updater.Executor.dll
    local unit
    for unit in rustserver-updater.service rustserver-updater-executor.socket rustserver-updater-executor@.service rustserver-updater-recovery.service; do
        printf 'managed updater unit\n' > "/opt/rustserver/updater/current/systemd/$unit"
    done
    [[ "$(bash "$step/45-updater-state.sh")" == READY ]]
    chmod 0666 /etc/rustserver/updater-github-token
    bash "$step/60-configure-updater-service.sh" refresh
    [[ "$(cat /etc/rustserver/updater-github-token)" == 'updater token' ]]
    [[ "$(stat -c '%a' /etc/rustserver/updater-github-token)" == 600 ]]
    grep -qx 'CUSTOM_SETTING=keep' /etc/rustserver/updater.env
    bash "$step/80-prepare-host.sh"
    cmp "$stage/deploy/config/protected-paths.json" /etc/rustserver/protected-paths.json
    [[ "$(stat -c '%U:%G:%a' /etc/rustserver/protected-paths.json)" == root:rustserver:640 ]]
    bash "$step/82-prepare-rust-snapshot-directories.sh"
    bash "$step/83-install-runtime-assets.sh"
    grep -qx '      - steamcmd-install:/home/steam/steamcmd' /opt/rustserver/runtime/steamcmd/compose.yml
    grep -qx '      - steamcmd-state:/home/steam/Steam' /opt/rustserver/runtime/steamcmd/compose.yml
    cmp "$stage/deploy/docker/steamcmd/scripts/update-rust.sh" /opt/rustserver/runtime/steamcmd/scripts/update-rust.sh
    grep -Fq -- '+app_update 258550 -beta public validate +quit' /opt/rustserver/runtime/steamcmd/scripts/update-rust.sh
    bash "$step/85-provision-systemd.sh"
    AssertPluginsProvisioning Development
    grep -qx 'Environment=RUSTSERVER_RELEASE_APPLY_PROTECTED_PATHS_FILE=/etc/rustserver/protected-paths.json' /etc/systemd/system/rustserver-control.service
    [[ "$(cat /etc/rustserver/plugins-github-token)" == 'updater token' ]]
    [[ "$(stat -c '%i' /etc/rustserver/plugins-github-token)" != "$(stat -c '%i' /etc/rustserver/updater-github-token)" ]]
    [[ ! -e /var/lib/rustserver/plugins/workspaces/plugins ]]
    [[ ! -e /var/lib/rustserver/plugins/workspaces/configs ]]
    [[ "$(cat /var/lib/rustserver/control/state.json)" == 'control state' ]]
    [[ "$(cat /var/lib/rustserver/snapshots/save)" == 'snapshot data' ]]
    [[ "$(cat /srv/rust/server/RustDedicated_Data/Managed/Facepunch.Sqlite.dll)" == 'rust dll' ]]
    [[ "$(cat /etc/rustserver/rcon-password)" == 'existing rcon' ]]
    [[ "$(cat /etc/rustserver/snapshots.env)" == 'individual snapshots settings' ]]
    [[ "$(stat -c '%U:%G:%a' /etc/rustserver/rcon-password)" == root:rustserver:640 ]]
    [[ "$(cat /etc/rustserver/rustserver-identity.env)" == "RUSTSERVER_GID=$(id -g rustserver)" ]]
    [[ "$(stat -c '%U:%G:%a' /etc/rustserver/rustserver-identity.env)" == root:root:644 ]]
    grep -qx 'EnvironmentFile=/etc/rustserver/rustserver-identity.env' /etc/systemd/system/rustserver-control.service
    [[ "$(stat -c '%U:%G' /srv/rust/server/RustDedicated_Data/Managed/Facepunch.Sqlite.dll)" == rustserver:rustserver ]]

    mkdir -p /var/lib/rustserver/plugins/workspaces/{plugins,configs}
    printf 'operator plugins workspace\n' > /var/lib/rustserver/plugins/workspaces/plugins/keep
    printf 'operator configs workspace\n' > /var/lib/rustserver/plugins/workspaces/configs/keep
    printf 'dedicated plugins token\n' > /etc/rustserver/plugins-github-token
    chmod 0666 /etc/rustserver/plugins-github-token
    printf 'rotated updater token\n' > /etc/rustserver/updater-github-token
    printf 'drifted plugin unit\n' > /etc/systemd/system/rustserver-plugins.service
    printf 'drifted credential drop-in\n' > /etc/systemd/system/rustserver-plugins.service.d/credentials.conf
    printf 'drifted unit\n' > /etc/systemd/system/rustserver-control.service
    printf '{"version":1,"rules":[{"path":"cfg/","action":"merge-preserve-existing"},{"path":"cfg/ai/","action":"replace-from-rust"}]}\n' > /etc/rustserver/protected-paths.json
    local expected_protected
    expected_protected="$(sha256sum /etc/rustserver/protected-paths.json | cut -d' ' -f1)"
    printf 'drifted compose\n' > /opt/rustserver/runtime/oxide/compose.yml
    printf 'drifted rust compose\n' > /opt/rustserver/runtime/rust-server/compose.yml
    printf '#!/bin/sh\n# obsolete SteamCMD script\n' > /opt/rustserver/runtime/steamcmd/scripts/update-rust.sh
    chmod 0777 /opt/rustserver/runtime /etc/rustserver/rcon-password
    setfacl -m u:12345:rw /etc/rustserver/rcon-password
    setfacl -m u:1000:r /etc/rustserver/rcon-password
    printf 'RUSTSERVER_GID=1\n' > /etc/rustserver/rustserver-identity.env
    bash "$step/30-prepare-directories.sh"
    bash "$step/80-prepare-host.sh"
    bash "$step/82-prepare-rust-snapshot-directories.sh"
    bash "$step/83-install-runtime-assets.sh"
    bash "$step/40-configure-updater.sh" Production
    bash "$step/85-provision-systemd.sh"
    AssertPluginsProvisioning Production
    [[ "$(sha256sum /etc/rustserver/protected-paths.json | cut -d' ' -f1)" == "$expected_protected" ]]
    [[ "$(stat -c '%U:%G:%a' /etc/rustserver/protected-paths.json)" == root:rustserver:640 ]]
    [[ "$(cat /etc/rustserver/plugins-github-token)" == 'dedicated plugins token' ]]
    [[ "$(stat -c '%U:%G:%a' /etc/rustserver/plugins-github-token)" == root:root:600 ]]
    [[ "$(cat /var/lib/rustserver/plugins/workspaces/plugins/keep)" == 'operator plugins workspace' ]]
    [[ "$(cat /var/lib/rustserver/plugins/workspaces/configs/keep)" == 'operator configs workspace' ]]
    cmp "$stage/deploy/systemd/rustserver-control.service" /etc/systemd/system/rustserver-control.service
    cmp "$stage/deploy/systemd/rustserver-plugins.service" /etc/systemd/system/rustserver-plugins.service
    cmp "$stage/deploy/docker/oxide/compose.yml" /opt/rustserver/runtime/oxide/compose.yml
    cmp "$stage/deploy/docker/rust-server/compose.yml" /opt/rustserver/runtime/rust-server/compose.yml
    cmp "$stage/deploy/docker/steamcmd/scripts/update-rust.sh" /opt/rustserver/runtime/steamcmd/scripts/update-rust.sh
    [[ "$(stat -c '%a' /opt/rustserver/runtime)" == 755 ]]
    grep -qx 'Environment=RUSTSERVER_RELEASE_APPLY_PROTECTED_PATHS_FILE=/etc/rustserver/protected-paths.json' /etc/systemd/system/rustserver-control.service
    [[ "$(stat -c '%U:%G:%a' /etc/rustserver/rcon-password)" == root:rustserver:640 ]]
    [[ "$(cat /etc/rustserver/rustserver-identity.env)" == "RUSTSERVER_GID=$(id -g rustserver)" ]]
    [[ "$(cat /etc/rustserver/rcon-password)" == 'existing rcon' ]]
    ! getfacl -cp /etc/rustserver/rcon-password | grep -q '12345'
    ! getfacl -cpn /etc/rustserver/rcon-password | grep -q '^user:1000:'

    mv /etc/rustserver/plugins-github-token "$stage/preserved-plugins-token"
    ln -s "$stage/preserved-plugins-token" /etc/rustserver/plugins-github-token
    if bash "$step/85-provision-systemd.sh" >/dev/null 2>&1; then
        echo 'Symlinked Plugins credential was accepted' >&2
        return 1
    fi
    [[ "$(cat "$stage/preserved-plugins-token")" == 'dedicated plugins token' ]]
    rm /etc/rustserver/plugins-github-token
    mv "$stage/preserved-plugins-token" /etc/rustserver/plugins-github-token
}

# Both Updater release channels must install the same secure Plugins startup settings.
AssertPluginsProvisioning() {
    local channel="$1"
    local unit=/etc/systemd/system/rustserver-plugins.service
    local credential=/etc/systemd/system/rustserver-plugins.service.d/credentials.conf
    [[ "$(cat /etc/rustserver/updater-release-channel)" == "$channel" ]]
    grep -qx 'Environment=PluginManagement__WorkspaceInitialization__Enabled=true' "$unit"
    grep -qx 'Environment=PluginManagement__Repositories__Plugins__WorkspacePath=/var/lib/rustserver/plugins/workspaces/plugins' "$unit"
    grep -qx 'Environment=PluginManagement__Repositories__Configs__WorkspacePath=/var/lib/rustserver/plugins/workspaces/configs' "$unit"
    grep -qx 'LoadCredential=github-token:/etc/rustserver/plugins-github-token' "$credential"
    grep -qx 'Environment=RUSTSERVER_PLUGINS_GITHUB_TOKEN_FILE=%d/github-token' "$credential"
    [[ "$(stat -c '%U:%G:%a' "$credential")" == root:root:644 ]]
    [[ "$(stat -c '%U:%G:%a' /etc/rustserver/plugins-github-token)" == root:root:600 ]]
}

Main "$@"
