#!/usr/bin/env bash
# Install optional terminal programs from one reviewed catalog.
set -Eeuo pipefail

step_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)"
deploy_dir="$step_dir/../.."
catalog="$deploy_dir/config/terminal-tools.tsv"
source "$deploy_dir/common/logging.sh"

# Validate all entries before changing the host.
Main() {
    ValidateToolCatalog
    FindSshUser
    work_dir="$(mktemp -d -t rustserver-tools.XXXXXXXX)"
    trap 'rm -rf -- "$work_dir"' EXIT
    DetermineArchitecture
    InstallCatalogTools
    EnsureBatAlias
    InstallReference
    ConfigureShellHelp
    Log SUC 'Terminal tools are ready'
}

# Accept only fixed installation methods, safe sources, and unique commands.
ValidateToolCatalog() {
    [[ -f "$catalog" && ! -L "$catalog" ]] || {
        Log ERR 'Terminal tools catalog is missing or unsafe'
        return 1
    }
    local line number=0 tabs
    local -A seen=()
    while IFS= read -r line || [[ -n "$line" ]]; do
        (( number+=1 ))
        if (( number == 1 )); then
            [[ "$line" == $'group\tcommand\texecutable\tmethod\tsource\tamd64\tarm64\tdescription' ]] || {
                Log ERR 'Invalid terminal tools catalog header'
                return 1
            }
            continue
        fi
        tabs="${line//$'\t'/}"
        if (( ${#line} - ${#tabs} != 7 )) ||
           [[ "$line" == *$'\r'* || "$line" == *$'\037'* ]]; then
            Log ERR "Invalid terminal tools catalog row $number"
            return 1
        fi
        ParseToolRow "$line"
        [[ -n "$tool_group" && -n "$tool_description" &&
           "$tool_command" =~ ^[a-z][a-z0-9-]*$ &&
           "$tool_executable" =~ ^[a-z][a-z0-9-]*$ ]] || {
            Log ERR "Invalid terminal tools catalog fields at row $number"
            return 1
        }
        [[ -z "${seen[$tool_command]:-}" ]] || {
            Log ERR "Duplicate terminal command: $tool_command"
            return 1
        }
        seen[$tool_command]=1
        case "$tool_method" in
            APT|PIPX)
                [[ "$tool_source" =~ ^[a-z][a-z0-9.+-]*$ &&
                   "$tool_amd64" == - && "$tool_arm64" == - ]] || {
                    Log ERR "Invalid package source at row $number"
                    return 1
                }
                ;;
            GITHUB)
                [[ "$tool_source" =~ ^[A-Za-z0-9][A-Za-z0-9_.-]*/[A-Za-z0-9][A-Za-z0-9_.-]*$ ]] || {
                    Log ERR "Invalid GitHub repository at row $number"
                    return 1
                }
                ValidateArtifactPattern "$tool_amd64" "$number"
                ValidateArtifactPattern "$tool_arm64" "$number"
                [[ "$tool_amd64" != - || "$tool_arm64" != - ]] || {
                    Log ERR "No GitHub artifacts at row $number"
                    return 1
                }
                ;;
            *)
                Log ERR "Unsupported installer method at row $number"
                return 1
                ;;
        esac
    done < "$catalog"
    (( number > 1 )) || { Log ERR 'Terminal tools catalog is empty'; return 1; }
}

# An artifact pattern can only match a known package/archive extension.
ValidateArtifactPattern() {
    local pattern="$1" number="$2"
    [[ "$pattern" == - ]] && return 0
    local stars="${pattern//[^*]/}"
    [[ "$pattern" =~ ^[A-Za-z0-9._*-]+\.(deb|tar\.gz|tar\.xz)$ &&
       "$pattern" != *..* && ${#stars} -le 1 ]] || {
        Log ERR "Unsafe artifact pattern at row $number"
        return 1
    }
}

# Read plain TSV fields; never evaluate them as shell code.
ParseToolRow() {
    IFS=$'\037' read -r tool_group tool_command tool_executable \
        tool_method tool_source tool_amd64 tool_arm64 tool_description \
        <<< "${1//$'\t'/$'\037'}"
}

# Use the original SSH account for Posting and interactive Bash aliases.
FindSshUser() {
    ssh_user="${SUDO_USER:-}"
    ssh_home=''
    if [[ -z "$ssh_user" || "$ssh_user" == root ]]; then
        Log WRN 'SSH user unavailable; skipping Posting and shell shortcuts'
        ssh_user=''
        return
    fi
    ssh_home="$(getent passwd "$ssh_user" | cut -d: -f6)"
    if [[ ! -d "$ssh_home" || -L "$ssh_home" ]]; then
        Log WRN 'SSH user home unavailable; skipping Posting and shortcuts'
        ssh_user=''
        ssh_home=''
    fi
}

# Choose release artifacts matching the Ubuntu architecture.
DetermineArchitecture() {
    architecture="$(dpkg --print-architecture)"
    case "$architecture" in
        amd64|arm64) ;;
        *) Log WRN "No GitHub binaries for $architecture" ;;
    esac
}

# Install APT only once, then try each optional program independently.
InstallCatalogTools() {
    local line apt_ready=0 need_apt=0 need_pipx=0
    while IFS= read -r line || [[ -n "$line" ]]; do
        ParseToolRow "$line"
        if ! ToolInstalled; then
            [[ "$tool_method" == APT ]] && need_apt=1
            [[ "$tool_method" == PIPX ]] && need_pipx=1
        fi
    done < <(tail -n +2 "$catalog")

    if (( need_apt )) || { (( need_pipx )) &&
        ! command -v pipx >/dev/null 2>&1; }; then
        if apt-get update; then
            apt_ready=1
        else
            Log WRN 'Cannot refresh optional terminal tool packages'
        fi
    fi

    while IFS= read -r line || [[ -n "$line" ]]; do
        ParseToolRow "$line"
        if ToolInstalled; then
            Log NTC "Preserving $tool_command"
            continue
        fi
        if InstallTool "$apt_ready"; then
            Log SUC "$tool_command installed"
        else
            Log WRN "Optional tool $tool_command is unavailable"
        fi
    done < <(tail -n +2 "$catalog")
}

# Recognize aliases and the user-local Posting executable.
ToolInstalled() {
    command -v "$tool_command" >/dev/null 2>&1 ||
        command -v "$tool_executable" >/dev/null 2>&1 ||
        { [[ "$tool_command" == posting ]] &&
          [[ -x "$ssh_home/.local/bin/posting" ]]; }
}

# Only the three supported installation methods can be called.
InstallTool() {
    local apt_ready="$1"
    case "$tool_method" in
        APT)
            (( apt_ready )) || return 1
            DEBIAN_FRONTEND=noninteractive apt-get install -y \
                --no-install-recommends "$tool_source" || return 1
            if [[ "$tool_command" == bat ]] && ! command -v bat >/dev/null 2>&1; then
                [[ -x /usr/bin/batcat ]] || return 1
                ln -s /usr/bin/batcat /usr/local/bin/bat
            fi
            ;;
        GITHUB) InstallGitHubTool ;;
        PIPX) InstallPipxTool "$apt_ready" ;;
    esac
    ToolInstalled
}

# Make Ubuntu's batcat available under its original bat command.
EnsureBatAlias() {
    command -v bat >/dev/null 2>&1 && return
    local batcat
    batcat="$(command -v batcat 2>/dev/null)" || return
    if [[ -e /usr/local/bin/bat || -L /usr/local/bin/bat ]]; then
        Log WRN 'Existing bat command path is not changed'
        return
    fi
    ln -s -- "$batcat" /usr/local/bin/bat ||
        Log WRN 'Cannot create bat alias'
}

# Download only matching Release assets with a published SHA-256 digest.
DownloadRelease() {
    local repo="$1" pattern="$2" metadata="$work_dir/release.json"
    local name url digest matches=0
    downloaded=''
    curl --fail --silent --show-error --location --retry 2 \
        --proto '=https' --proto-redir '=https' --max-time 40 \
        "https://api.github.com/repos/$repo/releases/latest" -o "$metadata" || return 1
    while IFS=$'\t' read -r name url digest; do
        [[ "$name" == $pattern ]] || continue
        [[ "$name" =~ ^[A-Za-z0-9._-]+$ &&
           "$url" == "https://github.com/$repo/releases/download/"* &&
           "$digest" =~ ^sha256:[a-fA-F0-9]{64}$ ]] || return 1
        (( matches+=1 ))
        (( matches == 1 )) || return 1
        downloaded="$work_dir/$name"
        curl --fail --silent --show-error --location --retry 2 \
            --proto '=https' --proto-redir '=https' --max-time 120 \
            --max-filesize 268435456 "$url" -o "$downloaded" || return 1
        printf '%s  %s\n' "${digest#sha256:}" "$downloaded" |
            sha256sum --check --status - || return 1
    done < <(jq -r '.assets[] | [.name, .browser_download_url, (.digest // "")] | @tsv' "$metadata")
    (( matches == 1 ))
}

# Select the supported package/archive for this CPU architecture.
InstallGitHubTool() {
    local pattern
    case "$architecture" in
        amd64) pattern="$tool_amd64" ;;
        arm64) pattern="$tool_arm64" ;;
        *) return 1 ;;
    esac
    [[ "$pattern" != - ]] || return 1
    Log INF "Downloading $tool_command from $tool_source"
    DownloadRelease "$tool_source" "$pattern" || return 1
    case "$downloaded" in
        *.deb) DEBIAN_FRONTEND=noninteractive apt-get install -y \
            --no-install-recommends "$downloaded" ;;
        *.tar.gz|*.tar.xz) InstallTarTool "$downloaded" ;;
        *) return 1 ;;
    esac
}

# Validate paths and file types before unpacking upstream archives.
CheckArchive() {
    local file="$1" item kind count=0
    local -A seen=()
    local names="$work_dir/archive-names" modes="$work_dir/archive-modes"
    tar -tf "$file" > "$names" || return 1
    tar -tvf "$file" > "$modes" || return 1
    while IFS= read -r item; do
        (( count+=1 ))
        (( count <= 20000 )) || return 1
        item="${item#./}"
        item="${item%/}"
        [[ -z "$item" ]] && continue
        [[ "$item" =~ ^[A-Za-z0-9._/-]+$ &&
           "$item" != /* && "$item" != *//* &&
           "$item" != .. && "$item" != ../* &&
           "$item" != */../* && "$item" != */.. ]] || return 1
        [[ -z "${seen[$item]:-}" ]] || return 1
        seen[$item]=1
    done < "$names"
    while IFS= read -r item; do
        kind="${item:0:1}"
        [[ "$kind" == - || "$kind" == d ]] || return 1
    done < "$modes"
}

# Install a verified binary or Helix together with its runtime.
InstallTarTool() {
    local file="$1" unpack="$work_dir/extract-$tool_command"
    local binary runtime
    CheckArchive "$file" || return 1
    mkdir -p -- "$unpack"
    tar -xf "$file" --no-same-owner --no-same-permissions -C "$unpack" || return 1
    binary="$(find "$unpack" -type f -name "$tool_command" -print -quit)"
    [[ -n "$binary" ]] || return 1
    if [[ "$tool_command" == hx ]]; then
        runtime="$(find "$unpack" -type d -name runtime -print -quit)"
        [[ -n "$runtime" ]] || return 1
        [[ ! -e /usr/local/lib/helix/runtime &&
           ! -L /usr/local/lib/helix/runtime ]] || return 1
        install -d -m 0755 /usr/local/lib/helix
        cp -a -- "$runtime" /usr/local/lib/helix/runtime || return 1
    fi
    install -D -m 0755 -- "$binary" "/usr/local/bin/$tool_command"
}

# Install Posting into the SSH account instead of the root account.
InstallPipxTool() {
    local apt_ready="$1"
    [[ -n "$ssh_user" && -n "$ssh_home" ]] || return 1
    if ! command -v pipx >/dev/null 2>&1; then
        (( apt_ready )) || return 1
        DEBIAN_FRONTEND=noninteractive apt-get install -y \
            --no-install-recommends pipx || return 1
    fi
    runuser -u "$ssh_user" -- env HOME="$ssh_home" \
        PIPX_BIN_DIR="$ssh_home/.local/bin" \
        PIPX_HOME="$ssh_home/.local/share/pipx" \
        pipx install "$tool_source"
}

# Keep the reference outside RustServer's Clean paths.
InstallReference() {
    install -D -m 0644 -o root -g root -- "$catalog" \
        /usr/local/share/rustserver/terminal-tools.tsv
    install -D -m 0755 -o root -g root -- "$deploy_dir/common/tools" \
        /usr/local/bin/tools
}

# Add help/info functions once without replacing existing shell settings.
ConfigureShellHelp() {
    [[ -n "$ssh_user" && -n "$ssh_home" ]] || return 0
    local rc="$ssh_home/.bashrc"
    local start='# >>> rustserver terminal tools >>>'
    local end='# <<< rustserver terminal tools <<<'
    if [[ -e "$rc" || -L "$rc" ]]; then
        [[ -f "$rc" && ! -L "$rc" &&
           "$(stat -c '%U' "$rc")" == "$ssh_user" ]] || {
            Log ERR 'SSH user .bashrc is unsafe'
            return 1
        }
        if grep -Fqx "$start" "$rc"; then
            grep -Fqx "$end" "$rc" || {
                Log ERR 'SSH user .bashrc has an incomplete tools block'
                return 1
            }
            return
        fi
        ! grep -Fqx "$end" "$rc" || {
            Log ERR 'SSH user .bashrc has an unmatched tools block'
            return 1
        }
    fi
    cat >> "$rc" <<'BASHRC'

# >>> rustserver terminal tools >>>
export PATH="$HOME/.local/bin:$PATH"
help() { if (( $# == 0 )); then command tools; else builtin help "$@"; fi; }
info() { if (( $# == 0 )); then command tools; else command info "$@"; fi; }
# <<< rustserver terminal tools <<<
BASHRC
    chown "$ssh_user" "$rc"
}

Main "$@"
