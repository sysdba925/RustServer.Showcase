#!/usr/bin/env bash
set -Eeuo pipefail

# Test only disposable containers and a synthetic secret; never touch the host secret.
Main() (
    local root image=cm2network/steamcmd:latest gid=23123 holder fixture config
    root="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd -P)"
    docker image inspect "$image" >/dev/null
    holder="$(docker create --network none --volume /fixture --entrypoint /bin/true "$image")"
    trap 'docker rm -v "$holder" >/dev/null' EXIT
    docker run --rm --network none --volumes-from "$holder" --user 0 \
        --entrypoint /bin/bash "$image" -ec \
        "printf 'synthetic-rcon\n' > /fixture/password; chown 0:$gid /fixture/password; chmod 0640 /fixture/password"
    if docker run --rm --network none --volumes-from "$holder" --user 1000:1000 \
        --entrypoint /bin/bash "$image" -ec 'test -r /fixture/password' 2>/dev/null; then
        echo 'UID 1000 can read the secret without its supplemental group' >&2; return 1
    fi
    docker run --rm --network none --volumes-from "$holder" --user 1000:1000 \
        --group-add "$gid" --entrypoint /bin/bash "$image" -ec \
        'test "$(id -u)" = 1000 && test "$(cat /fixture/password)" = synthetic-rcon'
    fixture="$(docker inspect --format '{{range .Mounts}}{{if eq .Destination "/fixture"}}{{.Source}}{{end}}{{end}}' "$holder")"
    [[ "$fixture" == /var/lib/docker/volumes/*/_data ]] || { echo 'Unexpected fixture path' >&2; return 1; }
    config="$(mktemp)"
    trap 'rm -f -- "$config" "$config.test"; docker rm -v "$holder" >/dev/null' EXIT
    RUSTSERVER_GID="$gid" RUST_SERVER_PATH=/tmp/rust-test RUST_SERVER_RCON_PORT=28016 \
        docker compose --env-file /dev/null -f "$root/docker/rust-server/compose.yml" config --format json > "$config"
    jq -e --arg gid "$gid" '.services["rust-server"].group_add == [$gid]' "$config" >/dev/null
    jq --arg secret "$fixture/password" '
        .services["rust-server"].volumes = [] |
        .services["rust-server"].ports = [] |
        del(.services["rust-server"].networks) |
        .services["rust-server"].network_mode = "none" |
        .services["rust-server"].entrypoint = ["/bin/bash", "-ec", "test \"$$(id -u)\" = 1000 && test \"$$(cat /run/secrets/rust_server_rcon_password)\" = synthetic-rcon"] |
        .secrets.rust_server_rcon_password.file = $secret
    ' "$config" > "$config.test"
    docker compose --project-name "rcon-smoke-${holder:0:12}" -f "$config.test" run --rm --no-deps rust-server
    if env -u RUSTSERVER_GID RUST_SERVER_PATH=/tmp/rust-test RUST_SERVER_RCON_PORT=28016 \
        docker compose --env-file /dev/null -f "$root/docker/rust-server/compose.yml" config >/dev/null 2>&1; then
        echo 'Compose accepted a missing RustServer GID' >&2; return 1
    fi
)

Main "$@"
