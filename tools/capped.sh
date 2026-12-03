#!/usr/bin/env bash
# Runs a heavy command (cargo, the Unity editor, the game, Godot) inside this
# project's shared cap: the systemd user slice `ffxu.slice` (MemoryMax 18G, no
# swap, at most 12 of the machine's cores in total, CPUWeight 50;
# ~/.config/systemd/user/ffxu.slice). Each command also gets its own scope,
# limited to FFXU_CPU_QUOTA (default 400%, four cores), so one job can't take
# the whole machine and several at once stay inside the slice's ceiling.
#
#   tools/capped.sh cargo build --release ...
#   tools/capped.sh unity run ...
#   FFXU_CPU_QUOTA=1200% tools/capped.sh ...   # a real-GPU benchmark that needs more
#
# The slice unit is installed on first use from tools/ffxu.slice, and updated
# when the tracked copy changes.
set -euo pipefail
unit="$HOME/.config/systemd/user/ffxu.slice"
here="$(cd "$(dirname "$0")" && pwd)"
if ! cmp -s "$here/ffxu.slice" "$unit" 2>/dev/null; then
    mkdir -p "$(dirname "$unit")"
    cp "$here/ffxu.slice" "$unit"
    systemctl --user daemon-reload
    # Apply the new limits to a running slice too (a restart would kill its jobs).
    if systemctl --user is-active -q ffxu.slice 2>/dev/null; then
        sed -n 's/^\(CPUQuota\|MemoryMax\|MemorySwapMax\|CPUWeight\|IOWeight\)=\(.*\)/\1=\2/p' "$unit" |
            xargs -r systemctl --user set-property --runtime ffxu.slice
    fi
fi
if ! systemctl --user is-active -q ffxu.slice 2>/dev/null; then
    systemctl --user start ffxu.slice
fi
export CARGO_BUILD_JOBS="${CARGO_BUILD_JOBS:-4}"
properties=()
if [[ ${1:-} == --runtime-max=* ]]; then
    seconds=${1#*=}
    [[ $seconds =~ ^[1-9][0-9]*$ ]] || { printf 'capped: expected a positive runtime in seconds\n' >&2; exit 2; }
    # Backstop an inner timeout: stop the whole cgroup, including reparented children.
    properties=(--property="RuntimeMaxSec=${seconds}s" --property=TimeoutStopSec=5s)
    shift
fi
exec systemd-run --user --scope -q --slice=ffxu.slice -p "CPUQuota=${FFXU_CPU_QUOTA:-400%}" "${properties[@]}" "$@"
