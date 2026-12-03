#!/usr/bin/env bash
# Runs a built Linux player on the GPU box (default host x-left: a Radeon on RADV) so its frames are real-GPU
# frames, not llvmpipe's. The owner prefers to watch these runs: the player opens a normal window on the box's
# desktop (Wayland). One GPU run at a time on the box: the box's shared lock, also taken by the browser port.
#
#   tools/xleft.sh sync [player-dir]           copy a player (default .build/player/linux64) to the box
#   tools/xleft.sh run [--timeout S] [--fresh] -- ARGS
#                                              run it there with ARGS; its log comes back to .scratch/xleft/.
#                                              --fresh: an empty data folder (no shared import cache linked in)
#   tools/xleft.sh fetch PATH...               copy files a run wrote back (PATH is STAMP/..., e.g. STAMP/data/x.png)
#
# The game is the box's one shared, read-only copy (FFXU_XLEFT_GAME, default /data/shared/ffx-game): never copy
# the game per agent. Every run sets FFX_NO_STEAM=1 and an isolated data folder, <lane>/.scratch/<stamp>/data on the
# box (under a .scratch folder, which the save self-checks require of their test data).
set -euo pipefail
root=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
host=${FFXU_XLEFT_HOST:-x-left}
game=${FFXU_XLEFT_GAME:-/data/shared/ffx-game}
# One folder per worktree on the box, so lanes don't replace each other's players.
lane=$(basename -- "$root")
remote=${FFXU_XLEFT_DIR:-ffxu-runs/$lane}
local_out=$root/.scratch/xleft
usage() { sed -n '2,12p' "$0" | sed 's/^# \{0,1\}//' >&2; exit 2; }

case ${1:-} in
    sync)
        player=${2:-${FFXU_PLAYER_DIR:-$root/.build/player}/linux64}
        [[ -x $player/FFXUnity.x86_64 ]] || { printf 'No player at %s; run tools/unity.sh build linux64.\n' "$player" >&2; exit 2; }
        ssh -o BatchMode=yes "$host" "mkdir -p '$remote/player' '$remote/.scratch'"
        rsync -a --delete "$player/" "$host:$remote/player/"
        printf 'Player synced to %s:%s/player\n' "$host" "$remote" ;;
    run)
        shift
        timeout=300
        link_cache=1
        while [[ ${1:-} == --* && ${1:-} != -- ]]; do
            case $1 in
                --timeout) timeout=$2; shift 2 ;;
                --fresh) link_cache=0; shift ;;   # an empty data folder, no import cache (some save checks need one)
                *) usage ;;
            esac
        done
        [[ ${1:-} == -- ]] && shift
        [[ $timeout =~ ^[1-9][0-9]*$ ]] || usage
        stamp=$(date +%Y%m%d-%H%M%S)
        mkdir -p "$local_out"
        quoted=$(printf '%q ' "$@")
        # The remote side: the shared GPU lock, the desktop's Wayland session, the shared game, a fresh data folder
        # per run (fresh documents and settings) with the lane's import cache (classic/) linked in so it survives
        # between runs, and the log beside them.
        # The player's own exit status is the script's.
        status=0
        ssh -o BatchMode=yes "$host" bash -s -- "$remote" "$game" "$stamp" "$timeout" "$link_cache" <<EOF || status=$?
set -euo pipefail
remote=\$1 game=\$2 stamp=\$3 timeout=\$4 link_cache=\$5
cd "\$remote"
[[ -x player/FFXUnity.x86_64 ]] || { echo 'No player on the box: run tools/xleft.sh sync first.' >&2; exit 2; }
[[ -f "\$game/FFX.exe" ]] || { echo "No game at \$game" >&2; exit 2; }
run=.scratch/\$stamp; mkdir -p "\$run" classic
if [[ \$link_cache == 1 ]]; then mkdir -p "\$run/data"; ln -sfn "\$PWD/classic" "\$run/data/classic"; fi
exec 8>"\$HOME/x-left-gpu.lock"
flock -n 8 || { echo 'Waiting for the GPU lock (another GPU run on this box)...' >&2; flock 8; }
export XDG_RUNTIME_DIR=/run/user/\$(id -u) WAYLAND_DISPLAY=\${WAYLAND_DISPLAY:-wayland-0}
export FFX_NO_STEAM=1 FFX_GAME_DIR="\$game"
status=0
timeout --kill-after=10 "\$timeout" nice -n 15 player/FFXUnity.x86_64 -force-vulkan -force-wayland \
    -logFile "\$PWD/\$run/player.log" --data-dir="\$PWD/\$run/data" $quoted || status=\$?
echo "x-left run \$run exit \$status" >&2
exit \$status
EOF
        rsync -a "$host:$remote/.scratch/$stamp/player.log" "$local_out/$stamp.log" 2>/dev/null || true
        printf 'Log: %s\n' "$local_out/$stamp.log"
        grep -m1 -E 'Renderer:|GfxDevice|Vulkan.*(device|Device)' "$local_out/$stamp.log" 2>/dev/null || true
        exit $status ;;
    fetch)
        shift; [[ $# -gt 0 ]] || usage
        mkdir -p "$local_out"
        for path; do rsync -a "$host:$remote/.scratch/$path" "$local_out/"; done ;;
    *) usage ;;
esac
