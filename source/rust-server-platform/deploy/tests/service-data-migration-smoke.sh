#!/usr/bin/env bash
set -Eeuo pipefail

Main() (
    (( EUID == 0 )) || { echo 'Run in an isolated root test container' >&2; return 1; }
    local root helper first second
    helper="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd -P)/common/migrate-service-data.sh"
    id rustserver >/dev/null
    root="$(mktemp -d)"
    trap 'rm -rf -- "$root"' EXIT
    chmod 0755 "$root"
    mkdir -p "$root/runtime/Managed" "$root/state"
    printf 'existing runtime\n' > "$root/runtime/Managed/Facepunch.Sqlite.dll"
    printf 'snapshot content\n' > "$root/state/snapshot"
    chmod 0644 "$root/runtime/Managed/Facepunch.Sqlite.dll"
    bash "$helper" runtime "$root/runtime"
    bash "$helper" state "$root/state"
    setfacl -m u:12345:rw "$root/runtime/Managed/Facepunch.Sqlite.dll"
    setfacl -m d:u:12345:rwx "$root/runtime/Managed"
    bash "$helper" runtime "$root/runtime"
    ! getfacl -cp "$root/runtime/Managed/Facepunch.Sqlite.dll" | grep -q '^user:12345:'
    ! getfacl -cp "$root/runtime/Managed" | grep -q '^default:user:12345:'
    [[ "$(cat "$root/runtime/Managed/Facepunch.Sqlite.dll")" == 'existing runtime' ]]
    [[ "$(cat "$root/state/snapshot")" == 'snapshot content' ]]
    [[ "$(stat -c '%U:%G' "$root/runtime/Managed/Facepunch.Sqlite.dll")" == rustserver:rustserver ]]
    setpriv --reuid="$(id -u rustserver)" --regid="$(id -g rustserver)" --clear-groups \
        sh -c 'printf "rust applied\n" > "$1"; printf "oxide applied\n" > "$1"' \
        sh "$root/runtime/Managed/Facepunch.Sqlite.dll"
    [[ "$(cat "$root/runtime/Managed/Facepunch.Sqlite.dll")" == 'oxide applied' ]]
    setpriv --reuid=1000 --regid=1000 --clear-groups \
        sh -c 'printf "steam data\n" > "$1"' sh "$root/runtime/steam-file"
    setpriv --reuid="$(id -u rustserver)" --regid="$(id -g rustserver)" --clear-groups \
        sh -c 'printf "updated\n" >> "$1"' sh "$root/runtime/steam-file"
    # An explicit container chmod can narrow the ACL mask; migration repairs it.
    setpriv --reuid=1000 --regid=1000 --clear-groups chmod 0644 "$root/runtime/steam-file"
    if setpriv --reuid="$(id -u rustserver)" --regid="$(id -g rustserver)" --clear-groups \
        sh -c 'printf "x" >> "$1"' sh "$root/runtime/steam-file" 2>/dev/null; then
        echo 'Expected restrictive container mode to mask the ACL' >&2; return 1
    fi
    bash "$helper" runtime "$root/runtime"
    setpriv --reuid="$(id -u rustserver)" --regid="$(id -g rustserver)" --clear-groups \
        sh -c 'printf "repaired\n" >> "$1"' sh "$root/runtime/steam-file"
    first="$(getfacl -cp "$root/runtime/Managed/Facepunch.Sqlite.dll")"
    bash "$helper" runtime "$root/runtime"
    second="$(getfacl -cp "$root/runtime/Managed/Facepunch.Sqlite.dll")"
    [[ "$first" == "$second" ]]
    local unit
    for unit in "$(dirname "$helper")"/../systemd/*.service; do
        grep -qx 'User=rustserver' "$unit"
        grep -qx 'Group=rustserver' "$unit"
    done
    tr -d '\r' < "$(dirname "$helper")/../systemd/rustserver-auth.service" |
        grep -qx 'LoadCredential=auth.env:/etc/rustserver/auth.env'
    ln "$root/state/snapshot" "$root/outside-link"
    if bash "$helper" state "$root/state" 2>/dev/null; then
        echo 'Hard link was not rejected' >&2; return 1
    fi
)

Main "$@"
