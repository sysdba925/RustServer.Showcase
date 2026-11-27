#!/usr/bin/env bash
set -Eeuo pipefail

# Staging is private on the host, setgid and owned by rustserver:rustserver.
# SteamCMD runs as its image UID; its files must be removable by rustserver.
umask 0002

restore_staging_access() {
  find /server -mindepth 1 -user "$(id -u)" -exec chmod g+rwX -- {} + || true
}

trap restore_staging_access EXIT

# The verified source archive may carry a legacy Steam beta (e.g. aux02).
# /server is an isolated preparation workspace, not the live game Runtime.
# Discard only its old app manifest so SteamCMD does not request restricted
# depot manifests while switching to the public branch.
rm -f -- /server/steamapps/appmanifest_258550.acf

/home/steam/steamcmd/steamcmd.sh +force_install_dir /server +login anonymous +app_update 258550 -beta public validate +quit
