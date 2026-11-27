#!/usr/bin/env bash
# Entry point for the new Ubuntu Installer.
set -Eeuo pipefail

script_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)"
exec bash "$script_dir/bootstrap/bootstrap.sh" "$@"
