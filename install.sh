#!/usr/bin/env bash
# Build and install the Account Requests plugin for Jellyfin 12.4.
set -euo pipefail

SRC_DIR="$(cd "$(dirname "$0")" && pwd)"
PLUGIN_SRC="$SRC_DIR/Jellyfin.Plugin.AccountRequests"
PLUGIN_ROOT="/var/lib/jellyfin/plugins"
DEST="$PLUGIN_ROOT/AccountRequests_1.3.0.0"

export DOTNET_CLI_HOME="${DOTNET_CLI_HOME:-/tmp/dotnethome}"
export DOTNET_NOLOGO=1

echo "== build"
dotnet build "$PLUGIN_SRC/Jellyfin.Plugin.AccountRequests.csproj" -c Release -o "$SRC_DIR/out"

echo "== install to $DEST"
sudo -n find "$PLUGIN_ROOT" -maxdepth 1 -type d -name 'AccountRequests_*' -exec rm -rf {} +
sudo -n mkdir -p "$DEST"
sudo -n install -m 644 "$SRC_DIR/out/Jellyfin.Plugin.AccountRequests.dll" "$DEST/Jellyfin.Plugin.AccountRequests.dll"
sudo -n install -m 644 "$SRC_DIR/meta.json" "$DEST/meta.json"
sudo -n chown -R jellyfin:jellyfin "$DEST"

echo "== restart jellyfin"
sudo -n systemctl restart jellyfin
sleep 8
systemctl is-active jellyfin
