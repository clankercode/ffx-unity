#!/usr/bin/env bash
set -euo pipefail
root=$(cd "$(dirname "$0")/.." && pwd)
cd "$root"
: "${FFXU_GUI_ISOLATION:?set FFXU_GUI_ISOLATION to the isolating-gui-runs skill directory}"
[[ $# -gt 0 ]] || set -- besaid
for scene; do
    case $scene in besaid|besaid-walk|luca|battle) ;; *) printf 'Unknown bench scene: %s\n' "$scene" >&2; exit 2;; esac
done
player=${FFXU_PLAYER_DIR:-$root/.build/player}/linux64/FFXUnity.x86_64
[[ -x $player ]] || { printf 'Build the Linux player with tools/unity.sh build linux64 first.\n' >&2; exit 2; }
export FFX_NO_STEAM=1 FFX_GAME_DIR="${FFX_GAME_DIR:-$(tools/find-game.sh)}"
scratch=$root/.scratch/b5
out=$scratch/bench
mkdir -p "$out" "$scratch/bench-data"
exec 9>"$scratch/bench.lock"
flock -n 9 || { printf 'A GPU benchmark is already running.\n' >&2; exit 2; }

print_row() {
    python3 -I - "$1" <<'PY'
import json, re, sys
try:
    with open(sys.argv[1]) as stream:
        d = json.load(stream)
    gpu = d['gpu']
    if not gpu or re.search(r'llvmpipe|softpipe|swiftshader|software|null|lavapipe', gpu, re.I):
        sys.exit(f'Refusing software or unknown renderer: {gpu!r}')
    if (d['width'], d['height']) != (1920, 1080):
        sys.exit('Benchmark is not 1920×1080')
    start, end, cores = d.get('load_1m_start', -1), d.get('load_1m_end', -1), d.get('logical_cpus', 0)
    load = f'{start:.1f}→{end:.1f}/{cores}' if min(start, end) >= 0 and cores > 0 else 'n/a'
    mean = 'meets' if d['fps'] >= 160 else 'misses'
    tail = 'meets' if d['p99_ms'] <= 6.25 else 'misses'
    print(f"{d['scene']:16} {d['fps']:9.1f} {d['mean_ms']:8.2f} {d['p99_ms']:8.2f} {mean:7} {tail:7} {load:19} {gpu}")
except (OSError, ValueError, KeyError) as exc:
    sys.exit(f'No usable benchmark report: {exc}')
PY
}
printf '%-16s %9s %8s %8s %7s %7s %-19s %s\n' 'Scene' 'FPS' 'Mean ms' 'P99 ms' 'Mean160' 'P99@160' '1m load start→end/CPU' 'GPU'
for scene; do
    json=$out/$scene.json
    log=$out/$scene.log
    rm -f -- "$json" "$log"
    args=("$player" -force-vulkan -screen-width 1920 -screen-height 1080 -screen-fullscreen 0
        --mute "--data-dir=$scratch/bench-data" "--documents=$scratch/bench-data/documents"
        "--bench=$scene" "--bench-json=$json" -logFile "$log")
    # Start the scope outside the sandbox: systemd-run requires the real user bus.
    if FFXU_CPU_QUOTA="${FFXU_CPU_QUOTA:-1200%}" tools/capped.sh nice -n 10 "$FFXU_GUI_ISOLATION/scripts/isolated-run" --wayland --size 1920x1080x24 --timeout 120 \
        --env "FFX_GAME_DIR=$FFX_GAME_DIR" --env FFX_NO_STEAM=1 -- "${args[@]}" -force-wayland >"$out/$scene.isolated.log" 2>&1 && print_row "$json"; then
        continue
    fi
    printf '%s: private run failed or did not reach the GPU; see %s\n' "$scene" "$out/$scene.isolated.log" >&2
    if [[ ${FFXU_BENCH_AGENT:-0} != 1 ]]; then
        printf 'To permit fallback to the dedicated Agent desktop, use FFXU_BENCH_AGENT=1.\n' >&2
        exit 1
    fi
    desktop_tool=$FFXU_GUI_ISOLATION/scripts/kwin-desktops
    if ! "$desktop_tool" desktops | grep -E '^[[:space:]]+[^[:space:]]+[[:space:]]+Agent$' >/dev/null; then
        printf 'Fallback requires an existing Agent desktop that is not active.\n' >&2
        exit 1
    fi
    [[ ! -f $log ]] || mv -- "$log" "$out/$scene.private.log"
    rm -f -- "$json"
    "$desktop_tool" launch-on Agent --class '^FFXUnity' --watch 135 \
        --log "$out/$scene.agent.log" -- timeout -k 5 120 env FFXU_CPU_QUOTA="${FFXU_CPU_QUOTA:-1200%}" tools/capped.sh nice -n 10 "${args[@]}" >&2
    print_row "$json"
done
