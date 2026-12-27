#!/usr/bin/env bash
# Runs a built Linux player on the test box (default host x-left: 16 cores, a Radeon on RADV). Every player run goes
# here, never on the machine the agents work on (the owner, 2026-12-04: players there took 3-6 GB of RAM each).
# Two kinds of run:
# - GPU (the default): a normal window on the box's desktop (Wayland, Vulkan), real-GPU frames. The owner likes to
#   watch these. Several run at once (the owner, 2026-12-04: the box holds 60 fps with more than one): each holds the
#   box's GPU lock shared. --exclusive holds it alone, for a benchmark, at most 300 s; shared runs queue behind it and
#   no new shared run jumps an exclusive one that waits (tmc's slot runs and ffx-wasm's benchmarks use the same lock).
# - Headless (--headless): muted, no window on the desktop. On x-left it's a hidden tmc run on the Radeon (Vulkan, a
#   virtual display the owner can watch in tmc's viewer); on x-alpha (no GPU) a private Xvfb (software GL). At most
#   three at once on x-left and four on x-alpha (shared slot locks), each in its own systemd scope with 6 GB of memory
#   and four cores, starting only with 10 GB of the box's memory free.
#
#   tools/xleft.sh sync [player-dir]           copy a player (default .build/player/linux64) to the box
#   tools/xleft.sh run [--headless] [--exclusive] [--timeout S] [--fresh] [--size WxH] [--api vulkan|glcore] -- ARGS
#                                              run it there with ARGS; its log comes back to .scratch/xleft/.
#                                              --fresh: an empty data folder (no shared import cache linked in)
#                                              --size WxH: sets -screen-width/-screen-height (default 1280x720 headless;
#                                                omitted on windowed runs so x-left's default 1861x1024 stays comparable;
#                                                on x-left's desktop, windowed sizes above the work area clamp to
#                                                1861x1024 on Vulkan/Wayland and 1861x1011 on --api glcore/XWayland
#                                                (glcore title bar also takes 37 px) — pass -screen-fullscreen 1 after --
#                                                for 1920x1080 or use --headless --size WxH so tmc grows KWin's display)
#                                              its log is scanned for repeated exceptions (tools/log-scan.py, more than
#                                                10 of one kind): a warning, or a failed run with FFXU_LOG_SCAN=fail
#   tools/xleft.sh sweep all|N...              the developer-save sweep (tools/sweep.py) on the box; results back in
#                                              .scratch/sweep/ (sync the player first)
#   tools/xleft.sh fetch PATH...               copy files a run wrote back (PATH is STAMP/..., e.g. STAMP/data/x.png)
#   tools/xleft.sh shot STAMP OUT.png          grab the X11 window of a running STAMP from outside the player (by its
#                                              recorded PID only; X11/XWayland runs such as --headless or --api glcore)
#   tools/xleft.sh dir                         print the lane's folder on the box (for scripts that rsync themselves)
#   tools/xleft.sh check                       which build the box's player was synced from; warns if a newer one is
#                                              built here (run prints the same before it starts)
#   tools/xleft.sh clean [--all]               delete the lane's run folders on the box (--all: its player too)
#
# The game is the box's one shared, read-only copy (FFXU_XLEFT_GAME, default /data/shared/ffx-game): never copy
# the game per agent. Every run sets FFX_NO_STEAM=1 and an isolated data folder, <lane>/.scratch/<stamp>/data on the
# box (under a .scratch folder, which the save self-checks require of their test data). The lanes' folders are on the
# box's large disk (/data/shared/ffxu-runs/<lane>; its home disk is nearly full).
#
# Two boxes (FFXU_XLEFT_HOST, or --host before the command, e.g. tools/xleft.sh --host x-alpha run --headless ...):
# - x-left: GPU runs and up to three headless runs; the game at /data/shared/ffx-game.
# - x-alpha (48 cores, 123 GB; a GTX 1050 Ti whose driver is broken, so software GL only): no runs or sweeps since
#   2026-12-04 (the owner: run only on boxes where we use the GPU); sync, dir, fetch and clean still work. The game at
#   /mnt/work-nvme/shared/ffx-game, the lanes' folders at /mnt/work-nvme/shared/ffxu-runs/<lane>.
# - x-boss (this machine; 32 cores, a Radeon 8060S): hidden runs only (run --headless), two at once through its own tmc
#   (game profile ffxu, ~/.config/tmc/games/ffxu); no windowed runs, benchmarks or sweeps. The game at
#   /data/shared/ffx-game, the lanes' folders at /data/shared/ffxu-runs/<lane>.
set -euo pipefail
root=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
host=${FFXU_XLEFT_HOST:-x-left}
if [[ ${1:-} == --host ]]; then host=$2; shift 2; fi
case $host in
    x-alpha) base=/mnt/work-nvme/shared slots=4 gpu=0 ;;
    x-boss) base=/data/shared slots=2 gpu=1 ;;
    *) base=/data/shared slots=3 gpu=1 ;;
esac
# x-boss, the agents' own machine (the owner, 2026-12-05: "we can run unity builds locally again ... load significantly
# down ... use our local tmc instance"): hidden tmc runs only, on its Radeon 8060S (RADV), two at once. No windowed GPU
# runs there (they'd open on the owner's desktop), no benchmarks and no sweep: those stay on x-left, so frame times
# and sweep scores keep comparing like with like.
if [[ $host == x-boss && ${1:-} == sweep ]]; then
    printf 'x-boss: the sweep stays on x-left (its scores compare runs there).\n' >&2; exit 2
fi
if [[ $host == x-boss && ${1:-} == run ]] && ! printf '%s\n' "$@" | sed '/^--$/q' | grep -qx -- --headless; then
    printf 'x-boss: hidden runs only (tools/xleft.sh --host x-boss run --headless ...); windowed GPU runs and benchmarks go to x-left.\n' >&2; exit 2
fi
# The owner, 2026-12-04: players run only on boxes where we use the GPU. x-alpha's GPU driver is broken (software GL
# only), so its runs and sweeps are refused; sync, dir, fetch and clean still work there.
if [[ $gpu == 0 && ${1:-} =~ ^(run|sweep)$ ]]; then
    printf '%s: no working GPU, so no player runs there (the owner, 2026-12-04). Use x-left.\n' "$host" >&2
    exit 2
fi
game=${FFXU_XLEFT_GAME:-$base/ffx-game}
# One folder per worktree on the box, so lanes don't replace each other's players.
lane=$(basename -- "$root")
remote=${FFXU_XLEFT_DIR:-$base/ffxu-runs/$lane}
local_out=$root/.scratch/xleft
usage() { sed -n '2,/^set -/p' "$0" | sed '$d' | sed 's/^# \{0,1\}//' >&2; exit 2; }
# A run uses whatever player the box has: say which build that is, and warn when this checkout has built a newer one
# since its last sync (a lane once spent its GPU turn on the old player, 2026-12-04). Never stops the run.
player_check() {
    local synced built
    synced=$(ssh -o BatchMode=yes "$host" "cat '$remote/player.synced' 2>/dev/null" || true)
    [[ $synced =~ ^[^\ ]+\ [0-9]+$ ]] || return 0
    built=$(stat -c %Y "${FFXU_PLAYER_DIR:-$root/.build/player}/linux64/FFXUnity_Data/Managed/FFXU.Runtime.dll" 2>/dev/null || echo 0)
    printf 'Player on the box: synced from %s\n' "${synced%% *}" >&2
    if (( built > ${synced##* } )); then
        printf 'Warning: this checkout built a newer player than the one on the box; run tools/xleft.sh sync first.\n' >&2
    fi
    return 0
}

case ${1:-} in
    sync)
        player=${2:-${FFXU_PLAYER_DIR:-$root/.build/player}/linux64}
        [[ -x $player/FFXUnity.x86_64 ]] || { printf 'No player at %s; run tools/unity.sh build linux64.\n' "$player" >&2; exit 2; }
        ssh -o BatchMode=yes "$host" "mkdir -p '$remote/player' '$remote/.scratch'"
        # -a's default quick check is size+mtime: a rebuilt but identical native plug-in would be copied again. --checksum
        # compares content, so a rebuild sends only the files that really changed (and the native
        # plug-in only when its hash changed). Over ssh rsync still uses its delta algorithm for the changed files.
        # --partial alone would leave a cut-short file in place of the good one (an interrupted sync = a broken player
        # that player.synced still calls the old build). Keep partial files aside and swap them all in at the end.
        rsync -a --delete-after --checksum --partial-dir=.rsync-partial --delay-updates --info=stats1 "$player/" "$host:$remote/player/"
        # which build this is, so a run can say so (and warn when a newer build is still only here)
        stamp_line="$(git -C "$root" rev-parse --short HEAD 2>/dev/null || echo unknown) $(stat -c %Y "$player/FFXUnity_Data/Managed/FFXU.Runtime.dll" 2>/dev/null || echo 0)"
        ssh -o BatchMode=yes "$host" "printf '%s\n' '$stamp_line' > '$remote/player.synced'"
        printf 'Player synced to %s:%s/player (%s)\n' "$host" "$remote" "${stamp_line%% *}" ;;
    dir) printf '%s:%s\n' "$host" "$remote" ;;
    check) player_check ;;
    run)
        shift
        timeout=300 link_cache=1 headless=0 size=1280x720 size_set=0 api=vulkan exclusive=0
        while [[ ${1:-} == --* && ${1:-} != -- ]]; do
            case $1 in
                --timeout) timeout=$2; shift 2 ;;
                --exclusive) exclusive=1; shift ;; # the GPU to itself (a benchmark), at most 300 s
                --api) api=$2; shift 2 ;;         # a GPU run's graphics API: vulkan (default) or glcore
                --fresh) link_cache=0; shift ;;   # an empty data folder, no import cache (some save checks need one)
                --headless) headless=1; shift ;;
                --size) size=$2; size_set=1; shift 2 ;;
                *) usage ;;
            esac
        done
        [[ ${1:-} == -- ]] && shift
        [[ $timeout =~ ^[1-9][0-9]*$ && $size =~ ^[1-9][0-9]*x[1-9][0-9]*$ && $api =~ ^(vulkan|glcore)$ ]] || usage
        if [[ $exclusive == 1 ]]; then
            [[ $headless == 0 ]] || { printf -- '--exclusive is for a GPU (windowed) run.\n' >&2; exit 2; }
            (( timeout <= 300 )) || { printf -- '--exclusive holds the whole GPU: at most --timeout 300 (the owner, 2026-12-04).\n' >&2; exit 2; }
        fi
        player_check
        # Vulkan runs as a Wayland client; OpenGL core (what the player picks on many Linux desktops) through XWayland
        if [[ $api == glcore ]]; then gpu_flags='-force-glcore'; else gpu_flags='-force-vulkan -force-wayland'; fi
        win_size_flags=""
        if [[ $size_set == 1 ]]; then
            win_size_flags="-screen-width ${size%x*} -screen-height ${size#*x}"
            has_mode=0
            for a in "$@"; do
                case $a in -screen-fullscreen|--window-mode=*|--fullscreen=*) has_mode=1; break ;; esac
            done
            (( has_mode )) || win_size_flags="$win_size_flags -screen-fullscreen 0"
        fi
        gpu_lock=""
        if [[ -n ${FFXU_XLEFT_GPU_LOCK:-} ]]; then gpu_lock=$(printf '%q' "$FFXU_XLEFT_GPU_LOCK"); fi
        if [[ $gpu == 0 && $headless == 0 ]]; then printf '%s has no GPU or desktop: add --headless, or use x-left.\n' "$host" >&2; exit 2; fi
        stamp=$(date +%Y%m%d-%H%M%S)-$$
        mkdir -p "$local_out"
        printf '%s\n' "$stamp" > "$local_out/latest.stamp"
        quoted=$(printf '%q ' "$@")
        # the same arguments as tmc --exe-arg=... options (a hidden run on a GPU box goes through tmc)
        tmc_args=$(for a in -screen-width "${size%x*}" -screen-height "${size#*x}" -screen-fullscreen 0 --mute "$@"; do
            printf '%q ' "--exe-arg=$a"; done)
        # Grow tmc's virtual display when --size needs more than its default 1920x1080 (with room for kwin's title bar).
        tmc_display=""
        if (( ${size%x*} > 1920 || ${size#*x} + 64 > 1080 )); then
            dw=$(( ${size%x*} > 1920 ? ${size%x*} : 1920 ))
            dh=$(( ${size#*x} + 64 > 1080 ? ${size#*x} + 64 : 1080 ))
            tmc_display="--display-size ${dw}x${dh}"
        fi
        lane_name=$(basename -- "$remote")
        xboss_priority=${FFXU_XBOSS_PRIORITY:-normal}
        xboss_note=${FFXU_XBOSS_NOTE:-$lane_name}
        xboss_hold_margin=${FFXU_XBOSS_HOLD_MARGIN:-60}
        [[ $xboss_hold_margin =~ ^[0-9]+$ ]] || xboss_hold_margin=60
        # the GPU-use logger the GPU runs use and x-boss's ffx-multiplayer hold queue (tools/xboss-hold.sh, sourced there
        # below); a failed copy never stops a run here (x-boss refuses to start without the helper)
        [[ $gpu == 1 ]] && rsync -a --rsync-path="mkdir -p '$remote/tools' && rsync" "$root/tools/gpu-others.sh" \
            "$root/tools/xboss-hold.sh" "$host:$remote/tools/" 2>/dev/null || true
        # The remote side: the shared game, a fresh data folder per run (fresh documents and settings) with the lane's
        # import cache (classic/) linked in so it survives between runs, and the log beside them. A GPU run holds the
        # box's GPU lock (shared, or alone with --exclusive) and opens a window on its desktop. A headless run on x-left is a hidden tmc run on the Radeon (the owner can watch
        # it in tmc's viewer); on x-alpha (no GPU) it takes one of the box's slots and its own Xvfb. Both run in a scope
        # with a memory and CPU limit. The player's own exit status is the script's.
        status=0
        ssh -o BatchMode=yes "$host" bash -s -- "$remote" "$game" "$stamp" "$timeout" "$link_cache" "$headless" "$size" "$slots" "$gpu" \
            "$(printf '%q' "$xboss_priority")" "$(printf '%q' "$xboss_note")" "$xboss_hold_margin" <<EOF || status=$?
set -euo pipefail
remote=\$1 game=\$2 stamp=\$3 timeout=\$4 link_cache=\$5 headless=\$6 size=\$7 slots=\$8 gpu=\$9 xboss_priority=\${10} xboss_note=\${11} xboss_hold_margin=\${12:-60}
cd "\$remote"
[[ -x player/FFXUnity.x86_64 ]] || { echo 'No player on the box: run tools/xleft.sh sync first.' >&2; exit 2; }
[[ -f "\$game/FFX.exe" ]] || { echo "No game at \$game" >&2; exit 2; }
run=.scratch/\$stamp; mkdir -p "\$run" classic
if [[ \$link_cache == 1 ]]; then mkdir -p "\$run/data"; ln -sfn "\$PWD/classic" "\$run/data/classic"; fi
export XDG_RUNTIME_DIR=/run/user/\$(id -u) FFX_NO_STEAM=1 FFX_GAME_DIR="\$game"
status=0
logged_exit=0
tmc=\$HOME/src/tm-ci-lease/tmc
# Retries two refusals that only mean "not yet": exit 75, another launch in progress (5 s, 24 times), and exit 1 with
# "every instance number in 40-49 is in use", all ten FFXU instances taken by runs queued for the GPU (15 s, up to an
# hour; build 093's x-left checks failed at once on it). tmc's run limit starts only when the game starts.
tmc_launch_retry() {
    local tmc=\$1 tries=0 full=0 status=0 err
    shift
    err=\$(mktemp)
    while :; do
        status=0
        # tmc's stderr reaches the caller and \$err through a pipeline, so \$err is complete once tee exits (a
        # process substitution on an external command runs in the child, which leaves \$! unset here)
        { "\$tmc" "\$@" 2>&1 1>&3 3>&- | tee "\$err" >&2; status=\${PIPESTATUS[0]}; } 3>&1 || true
        if [[ \$status == 75 ]] && (( tries < 24 )); then
            tries=\$((tries + 1))
            echo "tmc is launching another FFX Unity run; retry \$tries/24 in 5 s..." >&2
            sleep 5
        elif [[ \$status == 1 ]] && grep -q 'every instance number in .* is in use' "\$err" && (( full < 240 )); then
            full=\$((full + 1))
            echo "every FFX Unity instance on this box is taken (runs queued for the GPU); retry \$full/240 in 15 s..." >&2
            sleep 15
        else
            rm -f "\$err"
            return \$status
        fi
    done
}
if [[ \$headless == 1 && \$gpu == 1 && -x \$tmc ]]; then
    # tmc's own slots (the same ~/.ffxu-headless-N.lock files) and the GPU lock held shared; its scope sets the
    # memory and CPU limits; never wrapped in our own flock (tmc would wait for it forever)
    while (( \$(awk '/^MemAvailable:/ {print \$2}' /proc/meminfo) < 10 * 1024 * 1024 )); do
        echo 'Waiting for 10 GB of free memory on the box...' >&2; sleep 15
    done
    # ffx-multiplayer's live runs on x-boss (agreed 2026-12-06; FIFO + release priority in tools/xboss-hold.sh): while
    # the newest HOLDS/RELEASED line of their queue file is a HOLDS, at most one FFXU player here. Every player holds
    # ~/.ffxu-mp-hold.lock (fd 7) only while tmc runs: shared normally, alone while a HOLDS is open (in FIFO order via
    # ~/.ffxu-mp-hold.q/, with FFXU_XBOSS_PRIORITY=release ahead of lane runs). Output while fd 7 is open goes to
    # \$run/runner.{out,err} on disk so a dead/stalled ssh pipe can never block hold release, and a runner timeout caps
    # the held phase at --timeout + margin.
    if [[ \$(hostname -s) == x-boss ]]; then
        [[ -r tools/xboss-hold.sh ]] || { echo 'No tools/xboss-hold.sh on x-boss (the copy from tools/xleft.sh failed).' >&2; exit 2; }
        . "\$PWD/tools/xboss-hold.sh"
        held_xboss=0
        cleaning_xboss=0
        tmc_pid=""
        watchdog_pid=""
        tmc_out="\$PWD/\$run/runner.out"
        tmc_err="\$PWD/\$run/runner.err"
        tmc_rc_file="\$PWD/\$run/runner.rc"
        tmc_launch_epoch=0
        : > "\$tmc_out"
        : > "\$tmc_err"
        rm -f -- "\$tmc_rc_file"
        stop_tmc_child_and_instance() {
            if [[ -n \${tmc_pid:-} ]]; then
                local pgid="" i
                pgid=\$(ps -o pgid= -p "\$tmc_pid" 2>/dev/null | tr -d ' ' || true)
                kill -TERM "\$tmc_pid" 2>/dev/null || true
                if [[ -n \$pgid && \$pgid == "\$tmc_pid" ]]; then
                    kill -TERM -- -"\$pgid" 2>/dev/null || true
                fi
                for i in 1 2 3 4 5 6 7 8 9 10; do
                    kill -0 "\$tmc_pid" 2>/dev/null || break
                    sleep 0.2
                done
                kill -KILL "\$tmc_pid" 2>/dev/null || true
                if [[ -n \$pgid && \$pgid == "\$tmc_pid" ]]; then
                    kill -KILL -- -"\$pgid" 2>/dev/null || true
                fi
                wait "\$tmc_pid" 2>/dev/null || true
                tmc_pid=""
            fi
            local tmc_dir=\${FFXU_XBOSS_TMC_STATE_DIR:-\$HOME/.local/share/ffxu-multibox}
            if [[ -d \$tmc_dir && -x \$tmc ]]; then
                local inst=""
                inst=\$(python3 -I - "\$tmc_dir" "\$PWD/\$run/data" "\$tmc_launch_epoch" 7>&- 2>/dev/null <<'PY' || true
import glob, json, os, sys
tmc_dir, data_dir = sys.argv[1], sys.argv[2]
min_ep = float(sys.argv[3]) if len(sys.argv) > 3 and sys.argv[3] else 0.0
want = "--data-dir=" + data_dir
best_inst = ""
best_key = (-1.0, "")
for path in sorted(glob.glob(os.path.join(tmc_dir, "state-*.json"))):
    name = os.path.basename(path)
    if not (name.startswith("state-") and name.endswith(".json")):
        continue
    inst_s = name[6:-5]
    if not inst_s.isdigit():
        continue
    try:
        with open(path, encoding="utf-8") as fh:
            d = json.load(fh)
    except (OSError, ValueError):
        continue
    if not isinstance(d, dict):
        continue
    if want not in (d.get("argv") or []):
        continue
    lval = d.get("launched_epoch")
    if not isinstance(lval, (int, float)):
        try:
            lval = os.path.getmtime(path)
        except OSError:
            lval = 0.0
    if min_ep and float(lval) < min_ep - 2.0:
        continue
    phase = d.get("phase") or ""
    if ("exit_code" in d or "stopped_at" in d or phase in ("exited", "stopped")) and not d.get("dirty"):
        continue
    key = (float(lval), path)
    if key >= best_key:
        best_key = key
        best_inst = inst_s
if best_inst:
    print(best_inst)
PY
                )
                if [[ \$inst =~ ^[0-9]+$ ]]; then
                    timeout --kill-after=3 15 "\$tmc" stop --game ffxu -i "\$inst" </dev/null >>"\$tmc_err" 2>&1 7>&- || true
                fi
            fi
        }
        runner_cleanup() {
            local sig_rc=\${1:-}
            if (( cleaning_xboss )); then
                [[ -n \$sig_rc ]] && exit "\$sig_rc"
                return 0
            fi
            cleaning_xboss=1
            trap '' HUP INT TERM ALRM
            if [[ -n \${tmc_pid:-} ]] || { (( held_xboss && tmc_launch_epoch > 0 )) && [[ ! -f \$tmc_rc_file ]]; }; then
                stop_tmc_child_and_instance
            fi
            if (( held_xboss )); then
                xboss_hold_release
                held_xboss=0
            fi
            if [[ -n \${watchdog_pid:-} ]]; then
                kill "\$watchdog_pid" 2>/dev/null || true
                watchdog_pid=""
            fi
            if [[ \$sig_rc == 124 ]]; then
                local ft=\${FFXU_XBOSS_HOLD_FLUSH_TIMEOUT:-5}
                [[ \$ft =~ ^[1-9][0-9]*$ ]] || ft=5
                printf '%s\n' "\$(hostname) run \$run exit 124" >> "\$tmc_err"
                timeout --kill-after=2 "\$ft" bash -c 'cat "\$1"; cat "\$2" >&2' _ "\$tmc_out" "\$tmc_err" || true
            fi
            if [[ -n \$sig_rc ]]; then
                exit "\$sig_rc"
            fi
        }
        export FFXU_XBOSS_HOLD_DATA_DIR="\$PWD/\$run/data"
        xboss_hold_acquire "\$xboss_priority" "\$xboss_note"
        held_xboss=1
        [[ \$xboss_hold_margin =~ ^[0-9]+$ ]] || xboss_hold_margin=60
        runner_timeout=\$(( timeout + xboss_hold_margin ))
        kill_after=\${FFXU_XBOSS_HOLD_KILL_AFTER:-5}
        [[ \$kill_after =~ ^[1-9][0-9]*$ ]] || kill_after=5
        watchdog_secs=\$(( runner_timeout + kill_after + 5 ))
        trap 'runner_cleanup' EXIT
        trap 'runner_cleanup 129' HUP
        trap 'runner_cleanup 130' INT
        trap 'runner_cleanup 143' TERM
        trap 'printf "x-boss runner cap (%ss) reached; releasing hold and exiting\n" "\$runner_timeout" >> "\$tmc_err"; runner_cleanup 124' ALRM
        runner_pid=\${BASHPID:-\$\$}
        runner_start=""
        if _xboss_pid_info "\$runner_pid"; then runner_start=\$_xboss_proc_start; fi
        (
            spid=""
            trap '[[ -n \$spid ]] && kill "\$spid" 2>/dev/null || true; exit 0' TERM INT
            sleep "\$watchdog_secs" &
            spid=\$!
            wait "\$spid" 2>/dev/null || true
            if _xboss_pid_alive "\$runner_pid" "\$runner_start"; then
                kill -ALRM "\$runner_pid" 2>/dev/null || true
                sleep 20 &
                spid=\$!
                wait "\$spid" 2>/dev/null || true
                if _xboss_pid_alive "\$runner_pid" "\$runner_start"; then
                    kill -KILL "\$runner_pid" 2>/dev/null || true
                fi
            fi
        ) </dev/null >/dev/null 2>&1 7>&- &
        watchdog_pid=\$!
        tmc_launch_epoch=\$(date +%s 2>/dev/null || echo 0)
        export -f tmc_launch_retry
        timeout --kill-after="\$kill_after" "\$runner_timeout" \
            bash -c 'set -uo pipefail; rc_file=\$1; shift; rc=0; tmc_launch_retry "\$@" || rc=\$?; printf "%s\n" "\$rc" > "\$rc_file"; exit "\$rc"' \
            _ "\$tmc_rc_file" "\$tmc" launch --game ffxu $tmc_display --exe "\$PWD/player/FFXUnity.x86_64" --exe-arg=-force-vulkan \
            --exe-arg=-logFile --exe-arg="\$PWD/\$run/player.log" --exe-arg=--data-dir="\$PWD/\$run/data" \
            $tmc_args --holder "$lane_name" --note "tools/xleft.sh run --headless" --timeout "\$timeout" --wait-exit \
            </dev/null >"\$tmc_out" 2>"\$tmc_err" 7>&- &
        tmc_pid=\$!
        wait "\$tmc_pid" || status=\$?
        tmc_pid=""
        if [[ ! -f \$tmc_rc_file ]]; then
            if [[ -n \$watchdog_pid ]]; then
                kill "\$watchdog_pid" 2>/dev/null || true
                wait "\$watchdog_pid" 2>/dev/null || true
                watchdog_pid=""
            fi
            stop_tmc_child_and_instance
            xboss_hold_release
            held_xboss=0
            printf 'x-boss runner cap (%ss) reached; released hold and exiting\n' "\$runner_timeout" >> "\$tmc_err"
        else
            xboss_hold_release
            held_xboss=0
            if [[ -n \$watchdog_pid ]]; then
                kill "\$watchdog_pid" 2>/dev/null || true
                wait "\$watchdog_pid" 2>/dev/null || true
                watchdog_pid=""
            fi
        fi
        printf '%s\n' "\$(hostname) run \$run exit \$status" >> "\$tmc_err"
        logged_exit=1
        flush_timeout=\${FFXU_XBOSS_HOLD_FLUSH_TIMEOUT:-5}
        [[ \$flush_timeout =~ ^[1-9][0-9]*$ ]] || flush_timeout=5
        timeout --kill-after=2 "\$flush_timeout" bash -c 'cat "\$1"; cat "\$2" >&2' _ "\$tmc_out" "\$tmc_err" || true
    else
        tmc_launch_retry "\$tmc" launch --game ffxu $tmc_display --exe "\$PWD/player/FFXUnity.x86_64" --exe-arg=-force-vulkan \
            --exe-arg=-logFile --exe-arg="\$PWD/\$run/player.log" --exe-arg=--data-dir="\$PWD/\$run/data" \
            $tmc_args --holder "$lane_name" --note "tools/xleft.sh run --headless" --timeout "\$timeout" --wait-exit \
            || status=\$?
    fi
elif [[ \$headless == 1 ]]; then
    # the box's headless slots, shared by every lane
    trap 'exec 8>&- || true' EXIT
    slot=""
    while [[ -z \$slot ]]; do
        for n in \$(seq 1 "\$slots"); do
            exec 8>"\$HOME/.ffxu-headless-\$n.lock"
            if flock -n 8; then slot=\$n; break; fi
            exec 8>&-
        done
        [[ -n \$slot ]] || { echo "Waiting for a headless slot (\$slots players already running on the box)..." >&2; sleep 5; }
    done
    # the boxes are shared with other projects: start only with 10 GB of memory to spare
    while (( \$(awk '/^MemAvailable:/ {print \$2}' /proc/meminfo) < 10 * 1024 * 1024 )); do
        echo 'Waiting for 10 GB of free memory on the box...' >&2; sleep 15
    done
    export LP_NUM_THREADS=2 SDL_AUDIODRIVER=dummy
    unset WAYLAND_DISPLAY DISPLAY
    systemd-run --user --scope -q -p MemoryMax=6G -p MemorySwapMax=0 -p CPUQuota=400% \
        timeout --kill-after=10 "\$timeout" nice -n 15 \
        xvfb-run -a -s "-screen 0 \${size}x24" player/FFXUnity.x86_64 -force-glcore \
        -screen-width "\${size%x*}" -screen-height "\${size#*x}" -screen-fullscreen 0 --mute \
        -logFile "\$PWD/\$run/player.log" --data-dir="\$PWD/\$run/data" $quoted 8>&- || status=\$?
    exec 8>&-
else
    # The box's GPU lock (the owner, 2026-12-04: "most of the time we don't actually need or want exclusivity"). A
    # normal GPU run holds it shared, so several play at once. A benchmark (--exclusive, at most 300 s) holds it
    # alone. A shared run queues behind an exclusive holder, and doesn't start while an exclusive run waits, so a
    # benchmark gets its turn (tmc's slot runs take turns the same way).
    trap 'exec 8>&- || true' EXIT
    exclusive=$exclusive lockf=${gpu_lock:-\$HOME/x-left-gpu.lock}
    exec 8>"\$lockf"
    if [[ \$exclusive == 1 ]]; then
        flock -n -x 8 || { echo 'Waiting for the GPU to itself (other GPU runs on the box)...' >&2; flock -x 8; }
    else
        key=\$(printf '%02x:%02x:%d' \$(stat -L -c '%Hd %Ld %i' "\$lockf"))
        ex_held() { awk -v k="\$key" '\$2 == "FLOCK" && \$4 == "WRITE" && \$6 == k { f = 1 } END { exit !f }' /proc/locks; }
        ex_waiting() { awk -v k="\$key" '\$2 == "->" && \$3 == "FLOCK" && \$5 == "WRITE" && \$7 == k { f = 1 } END { exit !f }' /proc/locks; }
        tries=0
        while :; do
            if ex_held; then
                echo 'Waiting for a GPU benchmark to finish (it has the GPU to itself, 5 minutes at most)...' >&2
                flock -s 8; break
            fi
            if ! ex_waiting && flock -n -s 8; then
                # a woken exclusive waiter leaves /proc/locks for a moment while the kernel queues it again
                sleep 0.05; ex_waiting || break; flock -u 8
            fi
            (( tries++ % 120 == 0 )) && echo 'Waiting: a GPU benchmark is queued to have the GPU to itself...' >&2
            sleep 0.25
        done
    fi
    # The lock holds off the runs that take it exclusively, not the desktop or other programs. A benchmark waits up to
    # 30 s for those to be quiet. Every run logs the others' share of the GPU and the shader clock throughout
    # (tools/gpu-others.sh; the watcher doesn't keep the lock).
    gpuo=tools/gpu-others.sh watcher=""
    if [[ -x \$gpuo ]]; then
        [[ \$exclusive == 1 ]] && { \$gpuo quiet 30 10 >&2 8>&- || true; }
        \$gpuo watch 2 "\$PWD/player/FFXUnity.x86_64" "\$run/gpu-others.txt" 8>&- & watcher=\$!
    fi
    export WAYLAND_DISPLAY=\${WAYLAND_DISPLAY:-wayland-0} DISPLAY=\${DISPLAY:-:0}
    # the desktop's XWayland (display :0) takes mutter's auth file; Vulkan runs don't need it
    for auth in /run/user/\$(id -u)/.mutter-Xwaylandauth.*; do [[ -f \$auth ]] && export XAUTHORITY=\$auth; done
    timeout --kill-after=10 "\$timeout" bash -c '
        run=\$1; shift
        nice -n 15 "\$@" &
        pid=\$!
        printf "%s %s %s\n" "\$pid" "\${DISPLAY:-}" "\${XAUTHORITY:-}" > "\$run/window.pid"
        trap "kill -TERM \$pid 2>/dev/null || true; wait \$pid 2>/dev/null || true" TERM INT
        wait "\$pid"
    ' _ "\$run" "\$PWD/player/FFXUnity.x86_64" $gpu_flags $win_size_flags \
        -logFile "\$PWD/\$run/player.log" --data-dir="\$PWD/\$run/data" $quoted 8>&- || status=\$?
    exec 8>&-
    if [[ -n \$watcher ]]; then
        kill \$watcher 2>/dev/null || true; wait \$watcher 2>/dev/null || true
        echo "GPU during the run: \$(\$gpuo summary "\$run/gpu-others.txt")" >&2
    fi
fi
if (( ! logged_exit )); then
    flush_timeout=\${FFXU_XBOSS_HOLD_FLUSH_TIMEOUT:-5}
    [[ \$flush_timeout =~ ^[1-9][0-9]*$ ]] || flush_timeout=5
    timeout --kill-after=2 "\$flush_timeout" sh -c 'printf "%s\n" "\$1" >&2' _ "\$(hostname) run \$run exit \$status" || true
fi
exit \$status
EOF
        rsync -a "$host:$remote/.scratch/$stamp/player.log" "$local_out/$stamp.log" 2>/dev/null || true
        rsync -a "$host:$remote/.scratch/$stamp/gpu-others.txt" "$local_out/$stamp.gpu-others.txt" 2>/dev/null || true
        printf 'Log: %s\n' "$local_out/$stamp.log"
        grep -m1 -E 'Renderer:|GfxDevice|Vulkan.*(device|Device)' "$local_out/$stamp.log" 2>/dev/null || true
        # lane B130: an exception or error repeated more than 10 times in the run's log (tools/log-scan.py). It warns
        # by default; FFXU_LOG_SCAN=fail turns a clean exit into 1 (the release checks run it that way), =off skips it
        if [[ ${FFXU_LOG_SCAN:-warn} != off && -f $local_out/$stamp.log ]]; then
            scan_rc=0
            python3 -I "$root/tools/log-scan.py" --quiet "$local_out/$stamp.log" || scan_rc=$?
            if [[ $scan_rc == 1 && ${FFXU_LOG_SCAN:-warn} == fail && $status == 0 ]]; then status=1; fi
        fi
        exit $status ;;
    sweep)
        # The developer-save sweep (tools/sweep.py) on the box: the lane's synced player, the shared reference pictures
        # (/data/shared/ffxu-refs, synced from the main tree when they change), one headless slot for the whole sweep
        # (its players run one after another), and the results back in the lane's .scratch/sweep/. Its players stay on
        # a private Xvfb with software GL on either box, not tmc: the reference pictures were taken that way, so the
        # scores keep their meaning. x-left only, for now (see the host check above).
        shift
        common=$(git -C "$root" rev-parse --path-format=absolute --git-common-dir)
        refs_local=$(dirname -- "$common")/.scratch/refs/gd-ffx
        [[ -f $refs_local/manifest.json ]] || { printf 'No reference pictures at %s\n' "$refs_local" >&2; exit 2; }
        ssh -o BatchMode=yes "$host" "mkdir -p '$base/ffxu-refs' '$remote/tools' '$remote/.scratch/sweep'"
        rsync -a --delete "$refs_local/" "$host:$base/ffxu-refs/gd-ffx/"
        rsync -a "$root/tools/sweep.py" "$root/tools/compare-refs.py" "$host:$remote/tools/"
        status=0
        # ssh joins its arguments into one remote command line, so the sweep's own arguments are quoted twice: once
        # for that line, once for the eval below.
        ssh -o BatchMode=yes "$host" bash -s -- "$remote" "$game" "$slots" "$base" "$(printf '%q' "$(printf '%q ' "$@")")" <<'EOF' || status=$?
set -euo pipefail
remote=$1 game=$2 slots=$3 base=$4 args=$5
cd "$remote"
[[ -x player/FFXUnity.x86_64 ]] || { echo 'No player on the box: run tools/xleft.sh sync first.' >&2; exit 2; }
mkdir -p .build/player && ln -sfn "$PWD/player" .build/player/linux64
trap 'exec 8>&- || true' EXIT
slot=""
while [[ -z $slot ]]; do
    for n in $(seq 1 "$slots"); do
        exec 8>"$HOME/.ffxu-headless-$n.lock"
        if flock -n 8; then slot=$n; break; fi
        exec 8>&-
    done
    [[ -n $slot ]] || { echo 'Waiting for a headless slot...' >&2; sleep 5; }
done
export XDG_RUNTIME_DIR=/run/user/$(id -u) FFX_GAME_DIR="$game" FFXU_SWEEP_REMOTE=1 FFXU_REFS=$base/ffxu-refs/gd-ffx
eval "set -- $args"
status=0
nice -n 15 python3 -I tools/sweep.py "$@" 8>&- || status=$?
exec 8>&-
exit $status
EOF
        mkdir -p "$root/.scratch/sweep"
        rsync -a "$host:$remote/.scratch/sweep/" "$root/.scratch/sweep/"
        printf 'Sweep results: %s\n' "$root/.scratch/sweep"
        exit $status ;;
    fetch)
        shift; [[ $# -gt 0 ]] || usage
        mkdir -p "$local_out"
        for path; do rsync -a "$host:$remote/.scratch/$path" "$local_out/"; done ;;
    shot)
        # Grab the X11 window of a running STAMP from outside the player, touching only the PID recorded for STAMP.
        shift; [[ $# -eq 2 ]] || usage
        stamp=$1 out=$2
        [[ $stamp =~ ^[0-9]{8}-[0-9]{6}-[0-9]+$ ]] || { printf 'Bad stamp: %s\n' "$stamp" >&2; exit 2; }
        rsync -a --rsync-path="mkdir -p '$remote/tools' && rsync" "$root/tools/x11-grab.py" "$host:$remote/tools/"
        ssh -o BatchMode=yes "$host" bash -s -- "$remote" "$stamp" <<'EOF'
set -euo pipefail
remote=$1 stamp=$2
run="$remote/.scratch/$stamp"
exe="$remote/player/FFXUnity.x86_64"
pid="" display="" xauth=""
if [[ -f $run/window.pid ]]; then
    read -r pid display xauth < "$run/window.pid" || true
fi
if [[ -z $pid ]]; then
    info=$(python3 -I - "$run/data" "$exe" <<'PY'
import glob, json, os, sys
data_arg = "--data-dir=" + sys.argv[1]
exe = sys.argv[2]
for f in sorted(glob.glob(os.path.expanduser("~/.local/share/ffxu-multibox/state-*.json"))):
    try:
        d = json.load(open(f))
    except (OSError, ValueError):
        continue
    if d.get("phase") != "running":
        continue
    argv = d.get("argv") or []
    pid = d.get("game_pid")
    display = d.get("display") or ""
    if pid and display and argv and argv[0] == exe and data_arg in argv:
        print(pid, display)
        break
PY
    )
    if [[ -n $info ]]; then
        pid=${info%% *}
        display=${info#* }
    fi
fi
[[ -n $pid && -n $display ]] || { echo "shot: no running X11 player recorded for stamp $stamp" >&2; exit 3; }
[[ -n $xauth ]] && export XAUTHORITY=$xauth
python3 -I "$remote/tools/x11-grab.py" "$display" "$pid" "$run/x11-shot.png" "$exe"
EOF
        mkdir -p "$(dirname -- "$out")"
        rsync -a "$host:$remote/.scratch/$stamp/x11-shot.png" "$out" ;;
    clean)
        # The lane's own run folders on the box (logs, data folders, sweep results); --all also removes its player and
        # import cache, i.e. the lane's whole folder (when the lane is finished). Refuses while one of its players runs.
        all=0; [[ ${2:-} == --all ]] && all=1
        ssh -o BatchMode=yes "$host" bash -s -- "$remote" "$all" <<'EOF'
set -euo pipefail
remote=$1 all=$2
case $remote in */ffxu-runs/?*) ;; *) echo "Not a lane folder: $remote" >&2; exit 2 ;; esac
[[ -d $remote ]] || { echo "Nothing on the box at $remote"; exit 0; }
running=0
for pid in $(pgrep -x FFXUnity.x86_64 2>/dev/null || true); do
    if { tr '\0' '\n' 2>/dev/null < "/proc/$pid/cmdline" || true; } | grep -qxF -- "$remote/player/FFXUnity.x86_64"; then running=1; break; fi
done
if (( running )); then echo "A player from $remote is running; not cleaning." >&2; exit 3; fi
size=$(du -sh "$remote" | cut -f1)
if [[ $all == 1 ]]; then rm -rf -- "$remote"; echo "Removed $remote ($size)"
else rm -rf -- "$remote/.scratch"; mkdir -p "$remote/.scratch"; echo "Emptied $remote/.scratch (the folder was $size)"; fi
EOF
        ;;
    *) usage ;;
esac
