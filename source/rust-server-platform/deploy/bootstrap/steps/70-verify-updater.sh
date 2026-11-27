#!/usr/bin/env bash
# Verify API, socket, binding and Emergency UI after startup or on retry.
set -Eeuo pipefail

step_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)"
source "$step_dir/../../common/logging.sh"

# Check that Updater is running and ready to use.
Main() {
    Log INF 'Checking Updater and Executor readiness'
    CheckCurrentRelease
    WaitForHealth
    CheckServices
    CheckLocalListener
    CheckEmergency
    Log SUC 'Updater, Executor and Emergency UI are healthy'
}

# Confirm Updater points to a complete release.
CheckCurrentRelease() {
    local root=/opt/rustserver/updater
    local target
    [[ -L "$root/current" ]] ||
        { Log ERR 'Missing Updater current symlink'; return 1; }
    target="$(readlink -f "$root/current")"
    [[ "$target" == "$root/releases/"* && -d "$target" &&
       -f "$target/api/RustServer.Updater.Launcher.dll" &&
       -f "$target/executor/RustServer.Updater.Executor.dll" ]] ||
        { Log ERR 'Updater current bundle is incomplete'; return 1; }
}

# Confirm Updater and its supporting services are active.
CheckServices() {
    systemctl is-active --quiet rustserver-updater.service ||
        { Log ERR 'Updater API service is not active'; return 1; }
    systemctl is-active --quiet rustserver-updater-executor.socket ||
        { Log ERR 'Deployment Executor socket is not active'; return 1; }
    [[ -S /run/rustserver-deployment-executor.sock ]] ||
        { Log ERR 'Deployment Executor socket is absent'; return 1; }
    [[ "$(systemctl show -p Result --value \
        rustserver-updater-recovery.service)" == success ]] ||
        { Log ERR 'Updater recovery service failed'; return 1; }
}

# Make sure Updater listens only on this server.
CheckLocalListener() {
    local line
    local port=8080
    # Fixed loopback bind is required for the unauthenticated Emergency API.
    grep -qx 'RUSTSERVER_UPDATER_BIND_ADDRESS=127.0.0.1' \
        /etc/rustserver/updater.env &&
    grep -qx 'RUSTSERVER_UPDATER_PORT=8080' \
        /etc/rustserver/updater.env ||
        { Log ERR 'Updater bind address must be loopback'; return 1; }

    local found=0
    while IFS= read -r line; do
        [[ "$line" == *"127.0.0.1:$port"* ]] ||
            { Log ERR 'Updater port is exposed beyond loopback'; return 1; }
        found=1
    done < <(ss -H -ltn "sport = :$port")
    (( found > 0 )) ||
        { Log ERR 'Updater listener not found'; return 1; }
}

# Poll /health every 500 ms for up to 15 seconds and stop on Healthy.
WaitForHealth() {
    local deadline now remaining timeout_ms next_poll sleep_ms duration
    deadline=$(( $(date +%s%3N) + 15000 ))

    while :; do
        now=$(date +%s%3N)
        remaining=$(( deadline - now ))
        (( remaining > 0 )) || break
        next_poll=$(( now + 500 ))
        timeout_ms=$(( remaining < 500 ? remaining : 500 ))
        printf -v duration '%d.%03d' "$(( timeout_ms / 1000 ))" "$(( timeout_ms % 1000 ))"

        if curl --fail --silent --max-time "$duration" \
            http://127.0.0.1:8080/health 2>/dev/null |
            jq -e '.status == "Healthy"' >/dev/null 2>&1; then
            return 0
        fi

        now=$(date +%s%3N)
        remaining=$(( deadline - now ))
        (( remaining > 0 )) || break
        sleep_ms=$(( next_poll - now ))
        if (( sleep_ms > remaining )); then
            sleep_ms=$remaining
        fi
        if (( sleep_ms > 0 )); then
            printf -v duration '%d.%03d' "$(( sleep_ms / 1000 ))" "$(( sleep_ms % 1000 ))"
            sleep "$duration"
        fi
    done

    Log ERR 'Updater /health did not become Healthy within 15 seconds'
    Log ERR 'Updater systemd service status:'
    systemctl status rustserver-updater.service --no-pager --full >&2 || true
    Log ERR 'Last 30 Updater journal entries:'
    journalctl -u rustserver-updater.service -n 30 --no-pager >&2 || true
    return 1
}

# Confirm the Emergency UI can be reached after Updater becomes healthy.
CheckEmergency() {
    curl --fail --silent --show-error --max-time 10 \
        http://127.0.0.1:8080/emergency >/dev/null ||
        { Log ERR 'Updater /emergency is unavailable'; return 1; }
}

Main "$@"
