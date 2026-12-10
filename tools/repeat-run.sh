#!/usr/bin/env bash
# Runs one self-check N times on a test box and counts the verdicts (lane B212).
#
#   tools/repeat-run.sh [--host x-left|x-boss] [--windowed] [--name NAME] [--player SHA] [--timeout S] [--gap S] [--fresh] N -- <player args>
#
# Each run is `tools/xleft.sh run --headless --timeout S -- <player args>` on the box (x-left unless --host says
# otherwise; sync the player first), one after another; --windowed drops --headless for a check that needs sound (a
# normal window on the box's desktop, with `--audio` in the player args: a headless run is always muted). A run plays
# whatever player the box has: every line names the build it ran (the `ffx: build` line of its log), and with
# --player SHA (the commit the player was built from; its first characters are enough) a run on another player is
# FAILED and ends the batch. A run's verdict is the first `ffx selftest: PASS|FAIL (...)` line of its log: that is
# what is counted, whatever the exit code (a PASS line with another exit code is shown). A run with no verdict line
# (a crash, a timeout) counts as FAILED. A run that starts no player at all (the runner refused, or the box cannot be
# reached: no log) is FAILED and ends the batch. The logs are kept as .scratch/repeat/<name>/run-<n>.log beside
# their stderr, and listed in .scratch/repeat/<name>.txt with the exit code and how often the window lost and gained
# the focus during the run. Prints one line per run and a last line `repeat <name>: N runs, P passed, F failed`
# (`K of N runs` when the batch ended early). Exits 0 when every run passed, 1 otherwise, 2 for a usage error.
#
# Why: a self-test that passes nine times in a row can still fail the tenth on something outside its own code (a
# hidden window losing the desktop's keyboard focus), and one run shows nothing. An intermittent failure is shown
# by counting, N runs before a fix and N after:
#
#   tools/repeat-run.sh --name menu-pause --player a1b2c3d4 --timeout 150 20 -- \
#     --audio --selftest-movie --movie-natural --media-menu-pause --devsave=22 --speed=1
#
# FFXU_XLEFT (default tools/xleft.sh) is the runner called; the unit test (tools/tests/test_repeat_run.sh) stubs it.
set -euo pipefail
root=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
xleft=${FFXU_XLEFT:-$root/tools/xleft.sh}
host='' name=repeat player='' timeout=300 gap=0 fresh='' headless=--headless
usage() { sed -n '2,/^set -euo/p' "$0" | sed '$d' | sed 's/^# \{0,1\}//' >&2; exit 2; }
help() { sed -n '2,/^set -euo/p' "$0" | sed '$d' | sed 's/^# \{0,1\}//'; }
while [[ ${1:-} == --* && ${1:-} != -- ]]; do
    case $1 in
        --host) host=$2; shift 2 ;;     # the box tools/xleft.sh runs on (its default is x-left)
        --name) name=$2; shift 2 ;;     # names the folder and the list (letters, digits, dot, dash, underline)
        --player) player=$2; shift 2 ;; # the commit the box's player must be built from (a hex prefix)
        --timeout) timeout=$2; shift 2 ;; # each run's --timeout (seconds)
        --gap) gap=$2; shift 2 ;;        # seconds to wait between runs (a number; 0)
        --fresh) fresh=--fresh; shift ;; # an empty data folder for each run (tools/xleft.sh run --fresh)
        --windowed) headless=''; shift ;; # a window on the box's desktop, sound as the player args say
        -h|--help) help; exit 0 ;;
        *) usage ;;
    esac
done
runs=${1:-}
[[ $runs =~ ^[1-9][0-9]*$ && $timeout =~ ^[1-9][0-9]*$ && $gap =~ ^[0-9]+([.][0-9]+)?$ ]] || usage
[[ $player =~ ^([0-9a-fA-F]{4,40})?$ ]] || usage
[[ $name =~ ^[A-Za-z0-9][A-Za-z0-9._-]*$ ]] || usage
shift
[[ ${1:-} == -- ]] || usage
shift
(( $# )) || usage

out=$root/.scratch/repeat
rm -rf -- "$out/$name"
mkdir -p "$out/$name"
list=$out/$name.txt
{
    printf 'repeat %s: %s runs on %s of: %s\n' "$name" "$runs" "${host:-x-left}" "$*"
    [[ -z $fresh ]] || printf 'each with an empty data folder (--fresh)\n'
    [[ -z $player ]] || printf 'on the player built from %s (--player)\n' "$player"
} > "$list"

passed=0 failed=0 played=0
for ((i = 1; i <= runs; i++)); do
    if (( i > 1 && gap != 0 )); then sleep "$gap"; fi
    played=$i
    tag=$(printf 'run-%02d' "$i")
    status=0
    stdout=$("$xleft" ${host:+--host "$host"} run $headless $fresh --timeout "$timeout" -- "$@" 2> "$out/$name/$tag.stderr") || status=$?
    log=$(sed -n 's/^Log: //p' <<< "$stdout" | head -n 1)
    verdict='' build='' sha='' wrong='' lost=0 gained=0
    if [[ -n $log && -f $log ]]; then
        verdict=$(grep -m1 -E '^ffx selftest: (PASS|FAIL)' "$log" || true)
        build=$(tr -d '\r' < "$log" | sed -n 's/^ffx: build \(.*\)$/\1/p' | head -n 1)
        lost=$(grep -c 'ffx: focus lost' "$log" || true)
        gained=$(grep -c 'ffx: focus gained' "$log" || true)
        mv -- "$log" "$out/$name/$tag.log"
        rm -f -- "${log%.log}.gpu-others.txt"
    fi
    [[ $build =~ \`([0-9a-fA-F]+)\` ]] && sha=${BASH_REMATCH[1]}
    [[ -n $player && ${sha,,} != "${player,,}"* ]] && wrong=1
    if [[ $verdict == *': PASS'* && -z $wrong ]]; then
        result=PASS; ((passed++)) || true
    else
        result=FAIL; ((failed++)) || true
    fi
    [[ -n $verdict ]] || verdict="no verdict line${log:+; the log is kept}"
    [[ $verdict == *': PASS'* && $status == 0 && -z $wrong ]] || verdict="$verdict [exit $status]"
    [[ -z $wrong ]] || verdict="$verdict [another player than --player $player]"
    printf '%s  %s  player %s  focus lost %s gained %s  %s\n' "$tag" "$result" "${build:-unknown}" "$lost" "$gained" "$verdict" | tee -a "$list"
    if [[ -z $log ]]; then
        printf 'stopped after %d of %d runs: the last one started no player (its runner output: %s/%s.stderr)\n' \
            "$i" "$runs" "$out" "$name/$tag" | tee -a "$list"
        break
    fi
    if [[ $wrong ]]; then
        printf 'stopped after %d of %d runs: the box ran another player than --player %s (%s); run tools/xleft.sh sync first\n' \
            "$i" "$runs" "$player" "${build:-no build line in the log}" | tee -a "$list"
        break
    fi
done
if (( played == runs )); then of=''; else of=" of $runs"; fi
printf 'repeat %s: %d%s runs, %d passed, %d failed\n' "$name" "$played" "$of" "$passed" "$failed" | tee -a "$list"
printf 'Logs: %s/%s/  list: %s\n' "$out" "$name" "$list" >&2
(( failed == 0 ))
