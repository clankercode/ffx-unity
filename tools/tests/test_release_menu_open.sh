#!/usr/bin/env bash
# Unit tests for the menu-open check's verdict in tools/release.sh (lane B493). When both tries failed only the open
# timing gate and local-box was neither busy nor held up, the release confirms it itself: the same bench once more on
# test-box, alone on its GPU (--exclusive). A pass there is a flake: rc 0, a WARN line in the check's summary and one
# line in flakes.txt. A FAIL, a crash, a timeout, a run without a PASS line or a repeated exception there fails the
# release (rc 1, said in the summary). A busy or held local-box keeps its report-only WARN without a confirm, and any
# other failure (an idle heap gate, a crash, a stall) is never confirmed.
# run_check and the functions it calls are sourced from the script (as test_testbox_tmc_retry.sh does), localbox_busy is a
# stand-in, and so is tools/test-box.sh (not published): it answers each call with a canned run, so no box, player or build lock is
# touched. Everything is written under a temporary folder.
set -euo pipefail
repo=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)
release=$repo/tools/release.sh
for f in check_result_lines check_has_verdict set_check_state check_state check_summary_verdict menu_open_verdict run_check; do
    eval "$(sed -n "/^$f()/,/^}/p" "$release")"
done
[[ $(type -t run_check) == function ]] || { echo 'run_check not found in tools/release.sh' >&2; exit 1; }

tmp=$(mktemp -d)
trap 'rm -rf -- "$tmp"' EXIT
work=$tmp/repo
mkdir -p "$work/tools" "$tmp/logs"
cp "$repo/tools/log-scan.py" "$work/tools/"

# The stand-in for tools/test-box.sh (not published) (release.sh calls it by this path from the repository root). Each call is one line in
# $FAKE_CALLS. A run's answer is the next word of its box's plan ($FAKE_XBOSS, $FAKE_XLEFT: one word per call on that
# box, the last word repeating):
#   pass        the bench passes (exit 0)
#   timing      only the cold open is over the gate (exit 1); timing_warm: only the warm open
#   fail        over the gate on the confirm box too (exit 1)
#   idle        an idle heap gate failed (exit 1); mixed: the open gate and an idle gate
#   stall       the bench's own "timed out" FAIL line (exit 1)
#   crash       no result line (exit 139); timeout: killed at the run limit, no result line (exit 124)
#   silent      exit 0 without a PASS line (a self-check that never started)
#   noisy       PASS, with one exception repeated 11 times
#   missing     no log comes back (exit 255, as a failed ssh)
# $FAKE_NOTE is printed first on every local-box call (what a waiting run says). The run's log goes under $FAKE_LOGS and
# is named in the usual "Log: " line. The real script's refusals stay: --exclusive is for a windowed run of at most
# 300 s, and local-box takes hidden runs only.
cat > "$work/tools/test-box.sh (not published)" <<'EOF'
#!/usr/bin/env bash
set -u
printf '%s\n' "$*" >> "$FAKE_CALLS"
[[ ${1:-} == --host && ${3:-} == run ]] || { echo 'stand-in testbox.sh: expected: --host BOX run ...' >&2; exit 2; }
host=$2
shift 3
headless=0 exclusive=0 timeout=0
while [[ ${1:-} != -- ]]; do
    case $1 in
        --timeout) timeout=$2; shift 2 ;;
        --headless) headless=1; shift ;;
        --exclusive) exclusive=1; shift ;;
        *) shift ;;
    esac
done
if [[ $exclusive == 1 ]]; then
    [[ $headless == 0 ]] || { echo '--exclusive is for a GPU (windowed) run.' >&2; exit 2; }
    (( timeout <= 300 )) || { echo '--exclusive holds the whole GPU: at most --timeout 300' >&2; exit 2; }
fi
if [[ $host == local-box && $headless == 0 ]]; then
    echo 'local-box: hidden runs only; windowed GPU runs and benchmarks go to test-box.' >&2
    exit 2
fi
case $host in
    local-box) plan=${FAKE_XBOSS:-pass} ;;
    *) plan=${FAKE_XLEFT:-pass} ;;
esac
n=$(grep -c -- "^--host $host run " "$FAKE_CALLS")
read -r -a steps <<< "$plan"
step=${steps[n-1]:-${steps[-1]}}
log=$FAKE_LOGS/$host-$n.log
code=0

open_lines() {   # <cold menu_ms> <warm menu_ms> <cold gate> <warm gate>
    echo 'ffx pc-menu pause_edge: frame0_ms=5.000 frame1_ms=5.000 baseline_ms=4.000 delta_ms=1.000 samples=5 gate=reference'
    printf 'ffx pc-menu open_cold: frame0_ms=9.000 frame1_ms=4.000 baseline_ms=4.000 delta_ms=5.000 pause_edge_ms=1.000 menu_ms=%s panel0_ms=0.030 panel1_ms=0.023 open_call_ms=0.300 first_tick_ms=0.040 still_ms=1.100 box_hold_ms=0.000 gate=%s still_raw_ms=1.100\n' "$1" "$3"
    echo 'ffx pc-menu open_cold_threads: work0_ms=9.000 work1_ms=4.000 render0_ms=1.300 render1_ms=1.100 gpu0_ms=3.600 gpu1_ms=3.000 still=332x198'
    printf 'ffx pc-menu open_warm: frame0_ms=7.000 frame1_ms=3.800 baseline_ms=4.000 delta_ms=3.000 pause_edge_ms=1.000 menu_ms=%s panel0_ms=0.030 panel1_ms=0.023 open_call_ms=0.200 first_tick_ms=0.020 still_ms=0.900 box_hold_ms=0.000 gate=%s still_raw_ms=0.900\n' "$2" "$4"
}

if [[ $step == missing ]]; then
    echo "ssh: connect to host $host port 22: No route to host" >&2
    exit 255
fi
{
    echo 'Processor: stand-in (no box was touched)'
    case $step in
        pass) open_lines 3.21 1.17 pass pass; echo 'ffx selftest: PASS (pc-menu-bench: gates)' ;;
        timing) open_lines 6.42 0.31 fail pass; echo 'ffx selftest: FAIL (pc-menu-bench: open_cold menu_ms=6.42>6.0)'; code=1 ;;
        timing_warm) open_lines 2.10 6.11 pass fail; echo 'ffx selftest: FAIL (pc-menu-bench: open_warm menu_ms=6.11>6.0)'; code=1 ;;
        fail) open_lines 6.05 1.20 fail pass; echo 'ffx selftest: FAIL (pc-menu-bench: open_cold menu_ms=6.05>6.0)'; code=1 ;;
        idle)
            echo 'ffx pc-menu idle_warm: frames=120 heap=8300_B gc=0 ui_ms=0.412 menu_B=8200 ref_B=100 gate=fail'
            echo 'ffx selftest: FAIL (pc-menu-bench: idle_warm menu_B=8200 gc=0 ui_ms=0.412)'
            code=1 ;;
        mixed)
            open_lines 6.42 0.31 fail pass
            echo 'ffx pc-menu idle_warm: frames=120 heap=8300_B gc=0 ui_ms=0.412 menu_B=8200 ref_B=100 gate=fail'
            echo 'ffx selftest: FAIL (pc-menu-bench: open_cold menu_ms=6.42>6.0; idle_warm menu_B=8200 gc=0 ui_ms=0.412)'
            code=1 ;;
        stall) echo 'ffx selftest: FAIL (pc-menu-bench: timed out in IdleCold)'; code=1 ;;
        crash) code=139 ;;
        timeout) code=124 ;;
        silent) echo 'ffx pc-menu bench: started' ;;
        noisy)
            open_lines 3.21 1.17 pass pass
            for _ in 1 2 3 4 5 6 7 8 9 10 11; do
                echo 'InvalidOperationException: stand-in fault 7'
                echo '  at FFXU.Tests.Standin.Tick () [0x00001] in <stand-in>:0'
            done
            echo 'ffx selftest: PASS (pc-menu-bench: gates)' ;;
        *) echo "stand-in testbox.sh: unknown step $step" >&2; exit 99 ;;
    esac
} > "$log"
if [[ $host == local-box && -n ${FAKE_NOTE:-} ]]; then echo "$FAKE_NOTE"; fi
echo 'Player on the box: synced from abc1234'
echo "$host run .scratch/stand-in-$n exit $code"
echo "Log: $log"
if [[ $exclusive == 1 ]]; then
    echo 'GPU during the run: others 0.4% (gnome-shell 0.4), shader clock 2020 MHz, memory 875 MHz; box CPU 31% busy'
fi
exit "$code"
EOF
chmod +x "$work/tools/test-box.sh (not published)"
cd "$work"

# what run_check uses from the release script: the build number, the run folder, the release log and the synced boxes
export FAKE_CALLS=$tmp/calls FAKE_LOGS=$tmp/logs
n=000 keep=$work/.scratch/release-$n log=$work/.scratch/release-$n.log
pargs="--selftest-pc-menu-bench --devsave=7 --language=en --assume-focus --pc-menu-gate-ms=6"
hosts=(test-box local-box)
busy=0
localbox_busy() {
    if (( busy )); then echo 'local-box 1m load 17.42 >= 16'; return 0; fi
    return 1
}

# check <host> <that box's plan> [<other box's plan>]: one menu-open check on <host> through run_check, started and
# waited on as the release starts its checks (a background job: set -e stays on inside it). Sets status, calls (the
# stand-in's, one line each), summary, flakes and rel (the release log).
check() {
    local host=$1 pid
    if [[ $host == local-box ]]; then export FAKE_XBOSS=$2 FAKE_XLEFT=${3:-pass}; else export FAKE_XLEFT=$2 FAKE_XBOSS=${3:-pass}; fi
    rm -rf -- "$keep" "$log"; mkdir -p "$keep"
    # what an earlier attempt at this build number left: the check must not read or keep it
    printf 'stale\n' > "$keep/menu-open.confirm.out"; printf 'stale\n' > "$keep/menu-open.confirm.log"; printf 'stale\n' > "$keep/menu-open.confirm.scan"
    # and a first try's timing-only log: a first try that crashes copies no log, so a stale one must not count
    printf 'ffx selftest: FAIL (pc-menu-bench: open_cold menu_ms=6.42>6.0)\n' > "$keep/menu-open.try1.log"
    rm -f -- "$FAKE_CALLS"
    status=0
    run_check menu-open "$host" "$pargs" > "$tmp/run.out" 2>&1 &
    pid=$!
    wait "$pid" || status=$?
    calls=$(cat "$FAKE_CALLS" 2>/dev/null || true)
    summary=$(cat "$keep/menu-open.summary" 2>/dev/null || true)
    flakes=$(cat "$keep/flakes.txt" 2>/dev/null || true)
    rel=$(cat "$log" 2>/dev/null || true)
}
fail() {
    printf 'FAIL %s\n   status %s\n   calls:\n%s\n   summary:\n%s\n   flakes:\n%s\n   run output:\n%s\n' \
        "$*" "$status" "$calls" "$summary" "$flakes" "$(cat "$tmp/run.out" 2>/dev/null || true)" >&2
    exit 1
}
calls_on() { printf '%s\n' "$calls" | grep -c -- "^--host $1 run " || true; }
confirm_line='--host test-box run --exclusive --timeout 150 -- --selftest-pc-menu-bench --devsave=7 --language=en --assume-focus --pc-menu-gate-ms=6 --pc-menu-alloc-trace'
confirm_files_absent() { [[ ! -e $keep/menu-open.confirm.out && ! -e $keep/menu-open.confirm.log && ! -e $keep/menu-open.confirm.scan ]]; }
hint='-- menu-open: inspect open_cold/open_warm (UiOrder, PcMenuJit, PauseInfoView) or idle_* (heap/UI); confirm on test-box --exclusive with --selftest-pc-menu-bench --devsave=7 --language=en --assume-focus --pc-menu-alloc-trace'
warn_fail='-- menu-open: FAIL ('   # how a failed confirm's line starts

# 1. only the open gate failed twice on a quiet box, and the confirm on test-box passes: rc 0, the WARN line, one flakes line
for step in timing timing_warm; do
    check local-box "$step" pass
    [[ $status == 0 ]] || fail "case 1 ($step): rc $status, want 0"
    [[ $(calls_on local-box) == 2 ]] || fail "case 1 ($step): two tries on local-box expected"
    [[ $(printf '%s\n' "$calls" | grep -c -x -- "$confirm_line") == 1 ]] || fail "case 1 ($step): the confirm must run once as: $confirm_line"
    grep -q -F -- '-- menu-open: WARN (local-box open gate failed twice; confirmed on test-box --exclusive: PASS, cold 3.21 ms, warm 1.17 ms)' \
        <<< "$summary" || fail "case 1 ($step): no WARN line with the confirm's cold and warm times"
    [[ $summary == *"$hint"* && $summary == *'confirming on test-box --exclusive'* ]] || fail "case 1 ($step): hint and confirm lines"
    [[ $summary == *'confirm on test-box --exclusive: exit 0 after'* ]] || fail "case 1 ($step): the confirm's exit line"
    grep -q -F -- 'ffx selftest: PASS (pc-menu-bench: gates)' <<< "$summary" || fail "case 1 ($step): the confirm's result lines"
    grep -q -F -- 'GPU during the run:' <<< "$summary" || fail "case 1 ($step): the confirm's GPU line"
    grep -q -F -- 'log-scan: ok:' <<< "$summary" || fail "case 1 ($step): the confirm's log scan"
    [[ $(wc -l <<< "$flakes") == 1 ]] || fail "case 1 ($step): one flakes.txt line expected"
    grep -q -E '^[0-9T:+-]+ menu-open flake \(the open gate failed twice on local-box, passed alone on test-box --exclusive\): local-box: \(pc-menu-bench: open_(cold|warm) menu_ms=[0-9.]+>6\.0\); test-box cold 3\.21 ms, warm 1\.17 ms$' \
        <<< "$flakes" || fail "case 1 ($step): the flakes.txt line"
    [[ -f $keep/menu-open.confirm.out && -f $keep/menu-open.confirm.log ]] || fail "case 1 ($step): the confirm's output and log are kept"
    [[ -f $keep/menu-open.try1.log && -f $keep/menu-open.try1.out ]] || fail "case 1 ($step): the first try's log and output are kept"
    grep -q -F -- "$summary" <<< "$rel" || fail "case 1 ($step): the summary ends the release log"
done

# the flake line names the gate that failed
check local-box timing pass
[[ $flakes == *'local-box: (pc-menu-bench: open_cold menu_ms=6.42>6.0); test-box cold 3.21 ms, warm 1.17 ms' ]] || fail "case 1 (timing): the flakes line names the cold gate"
check local-box timing_warm pass
[[ $flakes == *'local-box: (pc-menu-bench: open_warm menu_ms=6.11>6.0); '* ]] || fail "case 1 (timing_warm): the flakes line names the warm gate"

# 2. only the open gate failed twice, and the confirm does not pass: rc 1, no WARN, no flake, the summary says why
check local-box timing fail
[[ $status == 1 ]] || fail "case 2 (FAIL): rc $status, want 1"
[[ $(printf '%s\n' "$calls" | grep -c -x -- "$confirm_line") == 1 ]] || fail "case 2 (FAIL): the confirm must run once"
[[ $summary == *'-- menu-open: FAIL (local-box open gate failed twice; not confirmed on test-box --exclusive: FAIL (pc-menu-bench: open_cold menu_ms=6.05>6.0)): the release fails' ]] \
    || fail "case 2 (FAIL): the summary must say the confirm failed"
[[ $summary != *'-- menu-open: WARN'* ]] || fail "case 2 (FAIL): no WARN line"
[[ -z $flakes ]] || fail "case 2 (FAIL): no flakes.txt line"
grep -q -F -- "$summary" <<< "$rel" || fail "case 2 (FAIL): the summary ends the release log"
for step in crash timeout silent noisy missing; do
    check local-box timing "$step"
    [[ $status == 1 ]] || fail "case 2 ($step): rc $status, want 1"
    [[ $(printf '%s\n' "$calls" | grep -c -x -- "$confirm_line") == 1 ]] || fail "case 2 ($step): the confirm must run once"
    [[ $summary == *'-- menu-open: FAIL (local-box open gate failed twice; not confirmed on test-box --exclusive: '*'): the release fails' ]] \
        || fail "case 2 ($step): the summary must say the confirm did not pass"
    [[ $summary != *'-- menu-open: WARN'* && -z $flakes ]] || fail "case 2 ($step): no WARN and no flake"
    grep -q -F -- "$summary" <<< "$rel" || fail "case 2 ($step): the summary ends the release log"
done
check local-box timing crash
[[ $summary == *'not confirmed on test-box --exclusive: exit 139 without a "ffx selftest: PASS" line'* ]] || fail "case 2 (crash): the reason"
check local-box timing timeout
[[ $summary == *'not confirmed on test-box --exclusive: exit 124 without a "ffx selftest: PASS" line'* ]] || fail "case 2 (timeout): the reason"
check local-box timing silent
[[ $summary == *'not confirmed on test-box --exclusive: exit 0 without a "ffx selftest: PASS" line'* ]] || fail "case 2 (silent): exit 0 is not a pass"
check local-box timing noisy
[[ $summary == *'not confirmed on test-box --exclusive: PASS, but its log repeats an exception (log-scan FAIL)'* ]] || fail "case 2 (noisy): the reason"
grep -q -F -- 'REPEATS' <<< "$summary" || fail "case 2 (noisy): the scan's lines"
check local-box timing missing
[[ $summary == *'confirm on test-box --exclusive: exit 255 after '*'(no log)'* ]] || fail "case 2 (missing): the exit line says no log"
grep -q -F -- 'ssh: connect to host test-box port 22: No route to host' <<< "$summary" || fail "case 2 (missing): the stand-in's last lines"

# 3. anything but the open timing gate: never confirmed, the check's own rc (1 for a FAIL line; a crash or a timeout
#    keeps its exit code), no WARN, no flake
for step in idle mixed stall crash timeout silent; do
    check local-box "$step" pass
    [[ $status != 0 ]] || fail "case 3 ($step): rc $status, want a failure"
    [[ $(calls_on local-box) == 2 && $(calls_on test-box) == 0 ]] || fail "case 3 ($step): two tries on local-box and no confirm"
    [[ $summary != *'-- menu-open: WARN'* && $summary != *"$warn_fail"* && -z $flakes ]] || fail "case 3 ($step): no verdict line and no flake"
    [[ $summary == *"$hint"* ]] || fail "case 3 ($step): the hint line"
    confirm_files_absent || fail "case 3 ($step): no confirm files"
    grep -q -F -- "$summary" <<< "$rel" || fail "case 3 ($step): the summary ends the release log"
done
check local-box mixed pass
grep -q -F -- 'ffx selftest: FAIL (pc-menu-bench: open_cold menu_ms=6.42>6.0; idle_warm menu_B=8200 gc=0 ui_ms=0.412)' <<< "$summary" \
    || fail "case 3 (mixed): the last try's FAIL line is in the summary"
# the brief's "both tries failed only the open gate": a first try that failed another gate (or crashed) is not excused
# by a timing-only second try (review of B493)
for first in idle crash stall missing; do
    check local-box "$first timing" pass
    [[ $status == 1 ]] || fail "case 3 ($first, then timing): rc $status, want 1"
    [[ $(calls_on local-box) == 2 && $(calls_on test-box) == 0 ]] || fail "case 3 ($first, then timing): no confirm"
    [[ $summary != *'-- menu-open: WARN'* && -z $flakes ]] || fail "case 3 ($first, then timing): no WARN and no flake"
    confirm_files_absent || fail "case 3 ($first, then timing): no confirm files"
done

# 4. a busy local-box: the report-only WARN as before, no confirm, rc 0, no flake
busy=1
check local-box timing pass
[[ $status == 0 ]] || fail "case 4 (busy): rc $status, want 0"
[[ $(calls_on local-box) == 2 && $(calls_on test-box) == 0 ]] || fail "case 4 (busy): no confirm on a busy box"
grep -q -F -- '-- menu-open: WARN (report-only: local-box 1m load 17.42 >= 16; confirm on test-box --exclusive)' <<< "$summary" \
    || fail "case 4 (busy): the existing WARN line"
[[ $summary != *'confirmed on test-box'* && -z $flakes ]] || fail "case 4 (busy): no confirm and no flake"
confirm_files_absent || fail "case 4 (busy): no confirm files"
# busy does not excuse another gate
check local-box idle pass
[[ $status == 1 && $(calls_on test-box) == 0 && $summary != *'-- menu-open: WARN'* ]] || fail "case 4 (busy, idle gate): rc 1, no WARN, no confirm"
busy=0
# held, or waiting, on a quiet box: the other report-only WARN, no confirm
export FAKE_NOTE='ffx-multiplayer holds local-box: one FFXU player at a time; you are 1st in line (next: release-000:menu-open)'
check local-box timing pass
[[ $status == 0 ]] || fail "case 4 (held): rc $status, want 0"
[[ $(calls_on local-box) == 2 && $(calls_on test-box) == 0 ]] || fail "case 4 (held): no confirm on a held box"
grep -q -F -- '-- menu-open: WARN (report-only: local-box was waiting/contended during the check; confirm on test-box --exclusive)' <<< "$summary" \
    || fail "case 4 (held): the existing WARN line"
[[ -z $flakes ]] || fail "case 4 (held): no flake"
confirm_files_absent || fail "case 4 (held): no confirm files"
busy=1
check local-box timing pass
grep -q -F -- '-- menu-open: WARN (report-only: local-box 1m load 17.42 >= 16; confirm on test-box --exclusive)' <<< "$summary" \
    || fail "case 4 (busy and held): the busy WARN comes first"
[[ $status == 0 && $(calls_on test-box) == 0 ]] || fail "case 4 (busy and held): rc 0, no confirm"
busy=0
unset FAKE_NOTE

# 5. no player of this release on test-box (every check was sent to local-box): no confirm, rc 1, the summary says why
hosts=(local-box)
export FFXU_RELEASE_BOX=local-box
check local-box timing pass
[[ $status == 1 ]] || fail "case 5: rc $status, want 1"
[[ $(calls_on local-box) == 2 && $(calls_on test-box) == 0 ]] || fail "case 5: no confirm without a player on test-box"
grep -q -F -- '-- menu-open: FAIL (local-box open gate failed twice; not confirmed on test-box --exclusive: this release synced no player there (FFXU_RELEASE_BOX=local-box)): the release fails' \
    <<< "$summary" || fail "case 5: the summary says why there was no confirm"
[[ -z $flakes ]] || fail "case 5: no flake"
confirm_files_absent || fail "case 5: no confirm files"
unset FFXU_RELEASE_BOX
hosts=(test-box local-box)

# 6. every check on test-box (FFXU_RELEASE_BOX=test-box): the hidden tries failed the gate there, the exclusive run on the
#    same box confirms it, and the lines name that box
export FFXU_RELEASE_BOX=test-box
check test-box 'timing timing pass'
[[ $status == 0 ]] || fail "case 6: rc $status, want 0"
[[ $(calls_on test-box) == 3 ]] || fail "case 6: two hidden tries and one confirm on test-box"
[[ $(printf '%s\n' "$calls" | grep -c -x -- "$confirm_line") == 1 ]] || fail "case 6: the confirm must run once"
grep -q -F -- '-- menu-open: WARN (test-box open gate failed twice; confirmed on test-box --exclusive: PASS, cold 3.21 ms, warm 1.17 ms)' \
    <<< "$summary" || fail "case 6: the WARN line names test-box"
grep -q -F -- 'menu-open flake (the open gate failed twice on test-box, passed alone on test-box --exclusive)' <<< "$flakes" \
    || fail "case 6: the flakes line names test-box"
unset FFXU_RELEASE_BOX

# 7. what must not change: a pass, and a pass on the retry, need no verdict at all (and, as in every case, the earlier
#    attempt's confirm files that check plants are gone afterwards)
check local-box pass
[[ $status == 0 && $(calls_on local-box) == 1 && $(calls_on test-box) == 0 ]] || fail "case 7 (pass): rc 0, one try, no confirm"
[[ $summary != *'-- menu-open: '* && -z $flakes ]] || fail "case 7 (pass): no verdict line"
confirm_files_absent || fail "case 7 (pass): the earlier attempt's confirm files are removed"
check local-box 'timing pass'
[[ $status == 0 && $(calls_on local-box) == 2 && $(calls_on test-box) == 0 ]] || fail "case 7 (retry): rc 0, two tries, no confirm"
[[ $summary == *'(retried once)'* && $summary != *'-- menu-open: WARN'* && -z $flakes ]] || fail "case 7 (retry): no verdict line"

printf 'release menu-open test: PASS (7 cases)\n'
