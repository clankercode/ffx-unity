#!/usr/bin/env bash
# Runs a heavy command (cargo, the Unity editor, the game, Godot) inside this
# project's shared cap: the systemd user slice `ffxu.slice` (MemoryMax 18G, no
# swap, at most 8 of the machine's cores in total, CPUWeight 50;
# ~/.config/systemd/user/ffxu.slice). Each command also gets its own scope,
# limited to FFXU_CPU_QUOTA (default 300%, three cores), so one job can't take
# the whole machine and several at once stay inside the slice's ceiling.
#
#   tools/capped.sh cargo build --release ...
#   tools/capped.sh unity run ...
#   FFXU_CPU_QUOTA=800% tools/capped.sh ...    # a real-GPU benchmark that needs more
#
# The slice unit is installed on first use from tools/ffxu.slice, and updated
# when the tracked copy changes.
set -euo pipefail
FFXU_LOCK_COMMAND="$0 $*"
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
# Players never start directly on this machine (the owner, 2026-12-04: they took 3-6 GB of RAM each). They run on the test box
# through tools/test-box.sh (not published) (headless with --headless, or a visible GPU run), or hidden here through tmc with
# tools/test-box.sh (not published) --host local-box run --headless (2026-12-05). Builds, cargo and the editor still run here.
if [[ ${FFXU_LOCAL_PLAYER:-} != 1 ]] && printf '%s\n' "$@" | grep -q -E '(^|/)FFXUnity\.x86_64$|^xvfb-run$|/sweep\.py$'; then
    printf 'capped: players run through tools/test-box.sh (not published): hidden here with --host local-box run --headless, or on test-box. See docs/lanes/RULES.md.\n' >&2
    exit 3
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
# A heavy build (cargo, the Unity CLI) waits for the machine-wide build lock (tools/shared.sh). tools/native.sh and
# tools/unity.sh take it themselves and their capped runs inherit it; this covers direct calls. The job keeps the
# lock's descriptor and releases it when it exits (Unity's helper servers don't keep inherited lock descriptors).
build=
for word in "$@"; do
    case $word in nice|-n|[0-9]*|env|*=*) continue ;; cargo|cargo-*|unity) build=1 ;; esac
    break
done
if [[ -n $build ]]; then
    root=$(cd -- "$here/.." && pwd)
    # shellcheck source=tools/shared.sh
    . "$here/shared.sh"
    take_build_lock
fi
# A direct cargo/Unity caller (native.sh and unity.sh take the lock themselves) must keep this shell alive until
# the job ends so the lock's release is logged. An exec would lose the EXIT trap. Direct commands that need no
# build lock keep the old exec path.
if [[ ${FFXU_BUILD_LOCKED:-} == 1 && -n ${FFXU_BUILD_LOCK_FD:-} ]]; then
    status=0
    systemd-run --user --scope -q --slice=ffxu.slice -p "CPUQuota=${FFXU_CPU_QUOTA:-300%}" "${properties[@]}" "$@" || status=$?
    exit "$status"
fi
exec systemd-run --user --scope -q --slice=ffxu.slice -p "CPUQuota=${FFXU_CPU_QUOTA:-300%}" "${properties[@]}" "$@"
