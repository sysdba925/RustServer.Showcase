#!/usr/bin/env bash
# Common Bootstrap output, sourced by each step and the coordinator.

Log() {
    local level="$1"
    local message="$2"
    local color=''
    local stream=1

    case "$level" in
        INF) color=$'\033[36m' ;;
        SUC) color=$'\033[32m' ;;
        WRN) color=$'\033[33m' ;;
        NTC) color=$'\033[38;5;208m' ;;
        ERR) color=$'\033[31m'; stream=2 ;;
        FTL) color=$'\033[95m'; stream=2 ;;
        *)
            printf '[BOOTSTRAP] Invalid log level: %s\n' "$level" >&2
            return 2
            ;;
    esac

    # Non-interactive SSH, redirected output and dumb terminals use plain text.
    if [[ -t "$stream" && -z "${NO_COLOR:-}" &&
          "${TERM:-dumb}" != dumb ]]; then
        if [[ "$level" == NTC && "${TERM:-}" != *256color* ]]; then
            color=$'\033[1;33m'
        fi
        printf '%s[BOOTSTRAP] [%s] %s\033[0m\n' \
            "$color" "$level" "$message" >&"$stream"
    else
        printf '[BOOTSTRAP] [%s] %s\n' \
            "$level" "$message" >&"$stream"
    fi
}
