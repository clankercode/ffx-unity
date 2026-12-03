#!/usr/bin/env bash
# Prints the FINAL FANTASY X/X-2 HD Remaster folder (Steam app 359870) and exits 0,
# or prints nothing and exits 1. Read-only: it only reads Steam's library list and
# the app's manifest.
#
#   export FFX_GAME_DIR="${FFX_GAME_DIR:-$(tools/find-game.sh)}"
#
# Order: FFX_GAME_DIR when it is a game folder; then every Steam library in
# libraryfolders.vdf of the usual Steam roots (native, ~/.steam, Flatpak).
set -euo pipefail

ok() { [[ -f "$1/FFX.exe" && -f "$1/data/FFX_Data.vbf" ]]; }

if [[ -n "${FFX_GAME_DIR:-}" ]] && ok "$FFX_GAME_DIR"; then
  printf '%s\n' "$FFX_GAME_DIR"
  exit 0
fi

roots=(
  "$HOME/.local/share/Steam"
  "$HOME/.steam/steam"
  "$HOME/.steam/root"
  "$HOME/.var/app/com.valvesoftware.Steam/.local/share/Steam"
)
for root in "${roots[@]}"; do
  vdf="$root/steamapps/libraryfolders.vdf"
  [[ -f "$vdf" ]] || continue
  # each library: a "path" line; the app's manifest names its folder
  while IFS= read -r lib; do
    manifest="$lib/steamapps/appmanifest_359870.acf"
    [[ -f "$manifest" ]] || continue
    dir=$(sed -n 's/^[[:space:]]*"installdir"[[:space:]]*"\(.*\)"[[:space:]]*$/\1/p' "$manifest" | head -n 1)
    [[ -n "$dir" ]] || continue
    game="$lib/steamapps/common/$dir"
    if ok "$game"; then
      printf '%s\n' "$game"
      exit 0
    fi
  done < <(sed -n 's/^[[:space:]]*"path"[[:space:]]*"\(.*\)"[[:space:]]*$/\1/p' "$vdf" | sed 's/\\\\/\\/g')
done
exit 1
