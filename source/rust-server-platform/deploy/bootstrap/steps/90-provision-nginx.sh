#!/usr/bin/env bash
# Install the reviewed Nginx routes with the Auth URL from persistent topology.
set -Eeuo pipefail

step_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)"
source "$step_dir/../../common/logging.sh"

# Install HTTP routing and validate it before starting or reloading Nginx.
Main() (
    local source_config="$step_dir/../../nginx/rustserver-web.conf"
    local source_landing="$step_dir/../../nginx/landing/index.html"
    local target=/etc/nginx/conf.d/rustserver-web.conf
    local default_site=/etc/nginx/sites-enabled/default
    local temporary previous='' auth_url installed=0 default_removed=0 changed=0

    ValidateSources
    ValidateTlsFiles
    ReadAuthUrl
    PrepareDirectories
    InstallConfiguration
    RemoveDefaultSite
    ApplyNginx
    Log SUC 'Nginx HTTP routing is ready'
)

# Verify that both committed Nginx resources are ordinary files.
ValidateSources() {
    [[ -f "$source_config" && ! -L "$source_config" &&
       -f "$source_landing" && ! -L "$source_landing" ]] ||
        { Log ERR 'Reviewed Nginx configuration or landing page is missing'; return 1; }
}

# Require the SSM-delivered development certificate and private key.
ValidateTlsFiles() {
    local file owner_mode
    for file in /etc/rustserver/tls/rust-clean.pem \
        /etc/rustserver/tls/rust-clean-key.pem; do
        owner_mode=root:root:644
        [[ "$file" == *-key.pem ]] && owner_mode=root:root:600
        [[ -f "$file" && ! -L "$file" && -s "$file" ]] ||
            { Log ERR "Missing or unsafe TLS file: $file"; return 1; }
        bash "$step_dir/../../common/ensure-metadata.sh" file "$file" root root "0${owner_mode##*:}"
    done
}

# Read the Auth loopback URL as data, without sourcing the topology file.
ReadAuthUrl() {
    local auth_line port
    bash "$step_dir/../../common/ensure-metadata.sh" file /etc/rustserver/topology.env root root 0644
    auth_line="$(grep '^RUSTSERVER_AUTH_URL=' /etc/rustserver/topology.env)" ||
        { Log ERR 'RUSTSERVER_AUTH_URL is missing from topology.env'; return 1; }
    auth_url="${auth_line#RUSTSERVER_AUTH_URL=}"
    auth_url="${auth_url%$'\r'}"
    [[ "$auth_url" =~ ^http://127\.0\.0\.1:([0-9]{1,5})$ ]] ||
        { Log ERR 'Auth URL must be a loopback HTTP URL'; return 1; }
    port="${BASH_REMATCH[1]}"
    (( 10#$port >= 1 && 10#$port <= 65535 )) ||
        { Log ERR 'Invalid Auth HTTP port'; return 1; }
}

# Prepare Nginx includes and reapply the Platform landing page.
PrepareDirectories() {
    EnsureDirectory /etc/rustserver/nginx 0755
    EnsureDirectory /etc/rustserver/nginx/applications.d 0750
    EnsureDirectory /opt/rustserver/landing 0755
    EnsureDirectory /opt/rustserver/web 0755
    EnsureDirectory /opt/rustserver/web/releases 0755
    EnsureLanding "$source_landing" /opt/rustserver/landing/index.html
}

# Install the substituted Nginx configuration and keep a rollback copy.
InstallConfiguration() {
    temporary="$(mktemp /etc/nginx/conf.d/.rustserver-web.XXXXXXXX)"
    trap 'rm -f -- "$temporary" "$previous"' EXIT
    # The source in Git stays unchanged; only this validated candidate is substituted.
    sed "s|__RUSTSERVER_AUTH_URL__|$auth_url|g" "$source_config" > "$temporary"
    ! grep -Fq '__RUSTSERVER_AUTH_URL__' "$temporary" ||
        { Log ERR 'Unresolved Auth URL in Nginx configuration'; return 1; }
    if [[ -e "$target" || -L "$target" ]]; then
        [[ -f "$target" && ! -L "$target" ]] ||
            { Log ERR 'Unsafe existing Nginx configuration'; return 1; }
        previous="$(mktemp /etc/nginx/conf.d/.rustserver-web-previous.XXXXXXXX)"
        cp -- "$target" "$previous"
    fi
    bash "$step_dir/../../common/install-config.sh" \
        "$temporary" "$target" root root 0644
    installed=1
    changed=1
}

# Remove only the Ubuntu default site symlink, preserving unrelated sites.
RemoveDefaultSite() {
    if [[ -e "$default_site" || -L "$default_site" ]]; then
        [[ -L "$default_site" &&
           "$(readlink -f -- "$default_site")" == /etc/nginx/sites-available/default ]] ||
            { RestoreConfig; Log ERR 'Unrecognized Nginx default site'; return 1; }
        rm -- "$default_site"
        default_removed=1
        changed=1
    fi
}

# Validate Nginx and reload or start it, restoring its previous state on failure.
ApplyNginx() {
    if ! nginx -t; then
        RestoreConfig
        Log ERR 'Nginx configuration invalid; previous configuration restored'
        return 1
    fi
    if systemctl is-active --quiet nginx.service; then
        if (( changed )) && ! systemctl reload nginx.service; then
            RestoreConfig
            systemctl reload nginx.service || true
            Log ERR 'Nginx reload failed; previous configuration restored'
            return 1
        fi
    elif ! systemctl enable --now nginx.service; then
        RestoreConfig
        Log ERR 'Nginx failed to start; previous configuration restored'
        return 1
    fi
}

# Restore the previous Nginx configuration and the Ubuntu default site.
RestoreConfig() {
    if (( installed )); then
        if [[ -n "$previous" ]]; then
            bash "$step_dir/../../common/install-config.sh" \
                "$previous" "$target" root root 0644
        else
            rm -f -- "$target"
        fi
    fi
    if (( default_removed )); then
        ln -s /etc/nginx/sites-available/default "$default_site"
    fi
}

# Prepare a root-owned directory without changing an existing directory.
EnsureDirectory() {
    local path="$1" mode="$2"
    [[ "$(dirname -- "$path")" == "$(realpath -e -- "$(dirname -- "$path")")" ]] ||
        { Log ERR "Unsafe directory parent: $path"; return 1; }
    if [[ -e "$path" || -L "$path" ]]; then
        [[ -d "$path" && ! -L "$path" ]] ||
            { Log ERR "Conflicting directory: $path"; return 1; }
        bash "$step_dir/../../common/ensure-metadata.sh" directory "$path" root root "$mode"
    else
        install -d -m "$mode" -o root -g root -- "$path"
    fi
}

# Reapply the Platform landing page.
EnsureLanding() {
    local source_file="$1" target="$2"
    bash "$step_dir/../../common/install-config.sh" \
        "$source_file" "$target" root root 0644
}

Main "$@"
