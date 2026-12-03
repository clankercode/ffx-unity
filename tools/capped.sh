#!/usr/bin/env bash
# Runs a heavy command (cargo, the Unity editor, the game, Godot) inside this
# project's shared cap: the systemd user slice `ffxu.slice` (MemoryMax 18G, no
# swap, CPUWeight 50; ~/.config/systemd/user/ffxu.slice). Everything heavy on
# the machine shares the one cap, so several jobs at once cannot exhaust the
# machine's memory, and they yield to its other work.
#
#   tools/capped.sh cargo build --release ...
#   tools/capped.sh unity run ...
#
# The slice unit is installed on first use from tools/ffxu.slice.
set -euo pipefail
unit="$HOME/.config/systemd/user/ffxu.slice"
here="$(cd "$(dirname "$0")" && pwd)"
if [[ ! -f "$unit" ]]; then
    mkdir -p "$(dirname "$unit")"
    cp "$here/ffxu.slice" "$unit"
    systemctl --user daemon-reload
fi
if ! systemctl --user is-active -q ffxu.slice 2>/dev/null; then
    systemctl --user start ffxu.slice
fi
export CARGO_BUILD_JOBS="${CARGO_BUILD_JOBS:-6}"
exec systemd-run --user --scope -q --slice=ffxu.slice "$@"
