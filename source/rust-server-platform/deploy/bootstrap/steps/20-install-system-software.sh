#!/usr/bin/env bash
# Install missing system software without replacing its configuration.
set -Eeuo pipefail

step_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)"
source "$step_dir/../../common/logging.sh"

# Prepare the software required by RustServer.
Main() {
    EnsureDocker
    EnsureDotNetRuntime
    EnsureNginx
    EnsureRequiredTools
    Log SUC 'Required system software is available'
}

# Install missing tools used by the installer.
EnsureRequiredTools() {
    local command_name package
    for command_name in curl git jq ss tar sha256sum nft setfacl; do
        if command -v "$command_name" >/dev/null 2>&1; then
            continue
        fi
        case "$command_name" in
            ss) package=iproute2 ;;
            sha256sum) package=coreutils ;;
            nft) package=nftables ;;
            setfacl) package=acl ;;
            *) package="$command_name" ;;
        esac
        InstallPackage "$package"
    done
}

# Install a needed Ubuntu package.
InstallPackage() {
    local package="$1"
    local status

    Log INF "Installing $package"
    apt-get update || {
        status=$?
        Log ERR 'APT package index update failed'
        return "$status"
    }
    DEBIAN_FRONTEND=noninteractive apt-get install -y \
        --no-install-recommends "$package" || {
        status=$?
        Log ERR "Cannot install $package"
        return "$status"
    }
}

# Make sure Docker is installed and running.
EnsureDocker() {
    Log INF 'Checking Docker'
    if ! command -v docker >/dev/null 2>&1; then
        InstallPackage docker.io
    fi
    if ! systemctl is-active --quiet docker.service; then
        Log INF 'Starting Docker daemon'
        systemctl start docker.service
    fi
    if ! docker info >/dev/null 2>&1; then
        Log ERR 'Docker daemon is unavailable'
        return 1
    fi
    Log SUC 'Docker is available'
}

# Make Microsoft's packages available when needed.
EnsureMicrosoftRepository() {
    if dpkg-query -W -f='${Status}' packages-microsoft-prod 2>/dev/null |
        grep -qx 'install ok installed'; then
        return
    fi
    if ! command -v curl >/dev/null 2>&1; then
        InstallPackage curl
    fi

    # Use a subshell so even a failed download removes temporary files.
    (
        set -Eeuo pipefail
        local temporary
        temporary="$(mktemp -d)"
        trap 'rm -rf -- "$temporary"' EXIT

        Log INF 'Installing Microsoft package repository'
        curl --fail --location --silent --show-error \
            'https://packages.microsoft.com/config/ubuntu/24.04/packages-microsoft-prod.deb' \
            --output "$temporary/packages-microsoft-prod.deb"
        dpkg-deb --field "$temporary/packages-microsoft-prod.deb" \
            Package >/dev/null
        dpkg -i "$temporary/packages-microsoft-prod.deb"
    )
}

# Check whether ASP.NET Core Runtime 10 is installed.
HasDotNetRuntime() {
    command -v dotnet >/dev/null 2>&1 &&
        dotnet --list-runtimes | grep -q '^Microsoft.AspNetCore.App 10\.'
}

# Make sure ASP.NET Core Runtime 10 is available.
EnsureDotNetRuntime() {
    Log INF 'Checking ASP.NET Core Runtime 10'
    if ! HasDotNetRuntime; then
        EnsureMicrosoftRepository
        InstallPackage aspnetcore-runtime-10.0
    fi
    if ! HasDotNetRuntime; then
        Log ERR 'ASP.NET Core Runtime 10 is unavailable'
        return 1
    fi
    Log SUC 'ASP.NET Core Runtime 10 is available'
}

# Make sure Nginx is installed.
EnsureNginx() {
    Log INF 'Checking Nginx'
    if ! command -v nginx >/dev/null 2>&1; then
        InstallPackage nginx
    fi
    if ! command -v nginx >/dev/null 2>&1; then
        Log ERR 'Nginx is unavailable'
        return 1
    fi
    Log SUC 'Nginx is available'
}

Main "$@"
