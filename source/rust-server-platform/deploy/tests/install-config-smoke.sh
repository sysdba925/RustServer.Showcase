#!/usr/bin/env bash
set -Eeuo pipefail

# Exercise overwrite, repeat Bootstrap and symlink protection without a VM.
Main() (
    local root helper user group backup
    root="$(mktemp -d)"
    trap 'rm -rf -- "$root"' EXIT
    helper="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd -P)/common/install-config.sh"
    user="$(id -un)"
    group="$(id -gn)"

    mkdir "$root/managed-directory"
    chmod 0777 "$root/managed-directory"
    setfacl -m u:12345:rwx,d:u:12345:rwx "$root/managed-directory"
    bash "$(dirname "$helper")/ensure-metadata.sh" directory "$root/managed-directory" "$user" "$group" 0750
    [[ "$(stat -c '%a' "$root/managed-directory")" == 750 ]]
    ! getfacl -cp "$root/managed-directory" | grep -q '12345'

    printf 'old\n' > "$root/config.env"
    printf 'new\n' > "$root/source"
    bash "$helper" "$root/source" "$root/config.env" "$user" "$group" 0640
    [[ "$(cat "$root/config.env")" == new ]]
    [[ "$(stat -c '%a' "$root/config.env")" == 640 ]]

    backup=("$root"/.config.env.bootstrap-backup.*)
    [[ "${#backup[@]}" == 1 && -f "${backup[0]}" ]]
    [[ "$(cat "${backup[0]}")" == old ]]
    [[ "$(stat -c '%a' "${backup[0]}")" == 600 ]]

    printf 'individual secret\n' > "$root/persistent"
    chmod 0666 "$root/persistent"
    setfacl -m u:12345:rw "$root/persistent"
    bash "$helper" "$root/source" "$root/persistent" "$user" "$group" 0600 preserve
    [[ "$(cat "$root/persistent")" == 'individual secret' ]]
    [[ "$(stat -c '%a' "$root/persistent")" == 600 ]]
    ! getfacl -cp "$root/persistent" | grep -q '^user:12345:'
    bash "$helper" "$root/source" "$root/persistent" "$user" "$group" 0600 preserve
    [[ "$(cat "$root/persistent")" == 'individual secret' ]]

    bash "$helper" "$root/source" "$root/config.env" "$user" "$group" 0640
    backup=("$root"/.config.env.bootstrap-backup.*)
    [[ "${#backup[@]}" == 1 ]]

    ln -s "$root/config.env" "$root/link.env"
    if bash "$helper" "$root/source" "$root/link.env" "$user" "$group" 0640 2>/dev/null; then
        echo 'Symlink target was not rejected' >&2
        return 1
    fi
    [[ -L "$root/link.env" ]]
    ln -s "$root/managed-directory" "$root/link-directory"
    if bash "$(dirname "$helper")/ensure-metadata.sh" directory "$root/link-directory" "$user" "$group" 0750 2>/dev/null; then
        echo 'Symlink directory was not rejected' >&2
        return 1
    fi
    if bash "$helper" "$root/source" "$root/link-directory/config" "$user" "$group" 0600 preserve 2>/dev/null; then
        echo 'Symlink ancestor was not rejected' >&2
        return 1
    fi
    ln "$root/persistent" "$root/hard-link"
    if bash "$helper" "$root/source" "$root/persistent" "$user" "$group" 0600 preserve 2>/dev/null; then
        echo 'Hard-linked target was not rejected' >&2
        return 1
    fi
)

Main "$@"
