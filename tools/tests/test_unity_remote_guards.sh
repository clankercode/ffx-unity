#!/usr/bin/env bash
# Unit tests for the guards tools/unity.sh's remote editor host gained in lane B566 (FFXU_UNITY_HOST), on the simulated
# host of tools/tests/lib_unity_fake_host.sh, with this machine's real slot functions (in the temporary checkout):
#   1. a remote run holds no local slot while it only waits for the host (a local editor check runs meanwhile);
#   2. a lost race for the host's lock gives the slots back until the host is free again;
#   3. a time limit ends the run on the host: the CLI, the helpers below it and one in a session of its own, and
#      nothing else (an unrelated process with the same name is never touched), with its caller alive or dead;
#   4. the private display: started for the editor, stopped after it, also at the time limit; off, failing, missing;
#   5. a crashed editor, a 0-byte, a missing and an unfinished results XML are a clear FAIL;
#   6. bad settings are refused before anything is taken;
#   7. the review of B566: the slots are given back when the host turns out busy after the project sync; a host
#      script that fails after it started its display, or whose notes nobody reads, still cleans up; a queue of lanes
#      is not told to go away; a slot a caller handed down is neither dropped nor taken again.
set -euo pipefail
export FAKE_HOST_REAL_LOCKS=1 FFXU_BUILD_SLOTS=1
. "$(dirname -- "${BASH_SOURCE[0]}")/lib_unity_fake_host.sh"
log=$FAKE_HOST_LOCK_LOG
# A line of the slot history: date, event, lock, pid, worktree, slot, wait, held, command.
logged() { awk -F'\t' -v e="$2" -v l="$3" -v p="pid=$1" '$2 == e && $3 == l && $4 == p' "$log"; }
first_line() {   # $1 = pid, $2 = event, $3 = lock: the number of the first such line in the history (0 = none)
    awk -F'\t' -v e="$2" -v l="$3" -v p="pid=$1" '$2 == e && $3 == l && $4 == p { print NR; found = 1; exit }
        END { if (!found) print 0 }' "$log"
}
all_dead() { local pid; for pid in $(recorded_pids); do alive "$pid" && return 1; done; return 0; }
exists() { [[ -e $1 ]]; }   # for wait_for, which runs its check as a command: `[[` is a keyword, not one
run() { start "$1" "$2" "${3:-}"; finish "$caller_pid"; }   # as run_caller, named for readability
session_tries() { grep -c "^ssh x-left bash -c 'set -euo pipefail" "$SIM_CALLS" || true; }

# --- 6. Bad settings: exit 2, a clear line, before any lock, ssh or rsync ----------------------------------------
: > "$SIM_CALLS"; : > "$SIM_RSYNC"
refused_setting() {   # $1 = the setting as `VAR=value`, $2 = the name the message must name
    local out=$tmp/s-$3.out
    run "$out" "export $1; main check" || true
    (( rc == 2 )) && grep -qF "FFXU_UNITY_REMOTE_$2" "$out" || fail "not refused with exit 2 ($1): rc=$rc $(head -c 300 "$out")"
}
refused_setting 'FFXU_UNITY_REMOTE_TIMEOUT=x' TIMEOUT t1
refused_setting 'FFXU_UNITY_REMOTE_TIMEOUT=' TIMEOUT t2
refused_setting 'FFXU_UNITY_REMOTE_TIMEOUT=-5' TIMEOUT t3
refused_setting 'FFXU_UNITY_REMOTE_KILL_GRACE=0' KILL_GRACE g1
refused_setting 'FFXU_UNITY_REMOTE_DISPLAY=2' DISPLAY d1
refused_setting 'FFXU_UNITY_REMOTE_DISPLAY=' DISPLAY d2
[[ ! -s $SIM_CALLS && ! -s $SIM_RSYNC && ! -e $log ]] || fail 'a bad setting reached a lock, ssh or rsync'
ok 'settings: a bad time limit, kill grace or display value is exit 2 with its name, nothing taken'

# --- 1. No local slot while the run only waits for the host ---------------------------------------------------
hold_host_lock 'some-lane: BuildLinux64 (PID 1, since 10:00)'
start "$tmp/w1.out" 'main test EditMode QuitCodes'; waiter=$caller_pid
wait_for 20 grep -qF 'Waiting for the other Unity job on x-left (held by: some-lane: BuildLinux64' "$tmp/w1.out"
[[ $(first_line "$waiter" acquired build.lock) == 0 && $(first_line "$waiter" acquired unity.lock) == 0 ]] \
    || fail "a slot was taken while the run only waits for the host: $(logged "$waiter" acquired build.lock)"
(( $(logged "$waiter" queued unity-host.lock | wc -l) == 1 )) || fail 'the wait for the host lock is not in the history'
start "$tmp/w2.out" 'export FFXU_UNITY_CHECK_MODE=editor FFXU_UNITY_MIRROR=0; main check' local; localpid=$caller_pid
finish "$localpid"; (( rc == 0 )) || fail "a local editor check could not run while a remote run waits: rc=$rc $(tail -c 300 "$tmp/w2.out")"
kill -0 "$waiter" 2>/dev/null || fail 'the remote run ended while the host was still busy'
grep -qF 'Waiting for the other Unity job' "$tmp/w1.out" || fail 'the remote run stopped waiting'
[[ $(first_line "$waiter" acquired build.lock) == 0 ]] || fail 'the remote run took a slot while the host was busy'
release_host_lock
finish "$waiter"; (( rc == 0 )) || fail "the remote test after the wait returned $rc: $(tail -c 400 "$tmp/w1.out")"
grep -q 'result="Passed"' "$(sed -n 's/^EditMode results: //p' "$tmp/w1.out")" || fail 'no passing XML after the wait'
q=$(first_line "$waiter" queued unity-host.lock); la=$(first_line "$localpid" acquired build.lock)
ra=$(first_line "$waiter" acquired build.lock); rr=$(first_line "$waiter" released build.lock)
(( q > 0 && q < la && la < ra && rr > ra )) || fail "order in the history: queued $q, local acquired $la, remote acquired $ra, released $rr"
logged "$waiter" acquired unity-host.lock | grep -qE $'\twait=[1-9][0-9]*s' || fail "the host lock's wait time is not logged: $(logged "$waiter" acquired unity-host.lock)"
(( $(logged "$waiter" acquired build.lock | wc -l) == 1 && $(logged "$waiter" released build.lock | wc -l) == 1 \
    && $(logged "$waiter" acquired unity.lock | wc -l) == 1 && $(logged "$waiter" released unity.lock | wc -l) == 1 )) \
    || fail 'the remote run did not take and give back one slot of each kind'
ok 'slots: held only once the host is free (a local editor check ran in the wait), one of each kind, all given back'

# --- 2. A lost race for the host lock: the slots go back until the host is free again -------------------------
mkdir -p "$tmp/loserace2"
cat > "$tmp/loserace2/flock" <<'EOF'
#!/bin/bash
# The host's flock: the first two exclusive tries on the editor lock lose the race (another job took the lock in
# between the probe and the take). This machine's own slot locks go through untouched.
if [[ $1 == --exclusive && $(readlink "/proc/$$/fd/9" 2>/dev/null || true) == */.unity-host.lock ]]; then
    n=$(cat "$SIM_LOST" 2>/dev/null || echo 0)
    if (( n < 2 )); then echo $((n + 1)) > "$SIM_LOST"; exit 1; fi
fi
exec "$REAL_FLOCK" "$@"
EOF
chmod +x "$tmp/loserace2/flock"
: > "$SIM_CALLS"; : > "$tmp/lost"
export SIM_LOST=$tmp/lost SIM_LOSERACE=$tmp/loserace2
start "$tmp/lr.out" 'export PATH="$SIM_LOSERACE:$PATH"; main test EditMode QuitCodes'; lr=$caller_pid
finish "$lr"; (( rc == 0 )) || fail "a run that lost the race twice returned $rc: $(tail -c 400 "$tmp/lr.out")"
(( $(session_tries) == 3 )) || fail "the editor was tried $(session_tries) times (3 expected)"
(( $(logged "$lr" acquired build.lock | wc -l) == 3 && $(logged "$lr" released build.lock | wc -l) == 3 \
    && $(logged "$lr" acquired unity.lock | wc -l) == 3 && $(logged "$lr" released unity.lock | wc -l) == 3 )) \
    || fail "a lost race did not give back and retake the slots: $(logged "$lr" acquired build.lock | wc -l) acquired, $(logged "$lr" released build.lock | wc -l) released"
a1=$(first_line "$lr" acquired build.lock); r1=$(first_line "$lr" released build.lock)
a2=$(awk -F'\t' -v p="pid=$lr" -v n="$r1" '$2 == "acquired" && $3 == "build.lock" && $4 == p && NR > n { print NR; exit }' "$log")
(( a1 < r1 && r1 < a2 )) || fail 'the slots were not given back between two tries'
ok 'slots: a lost race gives them back and takes them again with the next try (twice), all given back at the end'

# --- 3. The time limit: the run's whole tree is ended on the host, and nothing else ---------------------------
sleep 600 & unrelated=$!                 # the same command as the fake editor's helpers: not the run's, must survive
cleanup_unrelated() { kill "${unrelated:-}" 2>/dev/null || true; cleanup; }   # it is the test's own: it ends with the test
trap cleanup_unrelated EXIT
trap 'cleanup_unrelated; exit 130' INT TERM
export FFXU_UNITY_REMOTE_TIMEOUT=3 FFXU_UNITY_REMOTE_KILL_GRACE=2
: > "$SIM_TREE"; : > "$SIM_XVFB"
# No results XML: an editor that never got that far. (One that wrote a complete XML and then hung is judged by
# the file: see t5.)
start "$tmp/t1.out" 'export FAKE_UNITY_NOXML=1 FAKE_UNITY_TREE=1 FAKE_UNITY_HANG=1; main test EditMode QuitCodes'; t1=$caller_pid
wait_for 15 grep -q '^escaped ' "$SIM_TREE"
cli=$(awk '$1 == "cli" { print $2 }' "$SIM_TREE")
(( ${cli:-0} > 0 )) && alive "$cli" || fail 'the fake editor did not start'
xvfb=$(awk '{ print $2 }' "$SIM_XVFB")
t0=$SECONDS; finish "$t1"; took=$((SECONDS - t0))
(( rc == 124 )) || fail "an editor over the time limit came home as $rc: $(tail -c 400 "$tmp/t1.out")"
(( took <= 20 )) || fail "ending the run took ${took}s"
wait_for 5 all_dead || fail "something of the run outlived the time limit: $(recorded_pids | tr '\n' ' ')"
alive "$unrelated" || fail 'an unrelated process with the same command line was ended'
lock_free || fail 'the host lock is still held after the time limit'
wait_for 5 session_empty "$t1" || true
session_empty "$t1" || fail "processes left in the caller's session: $(left "$t1")"
grep -qF 'did not end within 3s: ending this run' "$tmp/t1.out" || fail 'the limit is not said on the host'
grep -qF 'FAIL: the editor on x-left did not end within 3s (FFXU_UNITY_REMOTE_TIMEOUT)' "$tmp/t1.out" || fail 'the time limit is not a clear FAIL at home'
grep -qF 'ending what is left of the run' "$tmp/t1.out" || fail 'the host did not say what it ended'
ok "time limit: CLI, helper and session-escaped helper ended in ${took}s, Xvfb stopped, lock free, exit 124; an unrelated process left alone"
# With its caller dead: the host still ends the run at the limit (nothing there waits for the caller).
: > "$SIM_TREE"
start "$tmp/t2.out" 'export FAKE_UNITY_NOXML=1 FAKE_UNITY_HANG=1; main test EditMode QuitCodes'; t2=$caller_pid
wait_for 15 grep -q '^cli ' "$SIM_TREE"
cli=$(awk '$1 == "cli" { print $2 }' "$SIM_TREE")
kill -KILL "$t2"; wait "$t2" 2>/dev/null || true
wait_for 20 all_dead || fail "a hung editor outlived its caller and the time limit: $(recorded_pids | tr '\n' ' ')"
wait_for 10 lock_free || fail 'the host lock is still held after a dead caller'"'"'s run reached the time limit'
(( $(first_line "$t2" released build.lock) == 0 )) || fail 'a killed caller ran a release'   # SIGKILL runs no trap
ok 'time limit: with its caller dead the host still ends the run and frees its lock; the slot died with the caller'
# A run that ignores TERM is killed after the kill grace.
: > "$SIM_TREE"
start "$tmp/t3.out" 'export FAKE_UNITY_NOXML=1 FAKE_UNITY_HANG=1 FAKE_UNITY_IGNORE_TERM=1; main test EditMode QuitCodes'; t3=$caller_pid
wait_for 15 grep -q '^cli ' "$SIM_TREE"
t0=$SECONDS; finish "$t3"; took=$((SECONDS - t0))
(( rc == 124 )) && (( took <= 20 )) || fail "an editor that ignores TERM: rc=$rc after ${took}s"
wait_for 5 all_dead || fail 'an editor that ignored TERM is still alive'
grep -qF 'still there 2s after TERM: killing' "$tmp/t3.out" || fail 'the kill after the grace is not said'
ok 'time limit: a run that ignores TERM is killed 2s later'
# No limit (FFXU_UNITY_REMOTE_TIMEOUT=0): the editor is left alone.
: > "$SIM_TREE"
start "$tmp/t4.out" 'export FAKE_UNITY_NOXML=1 FAKE_UNITY_HANG=1 FFXU_UNITY_REMOTE_TIMEOUT=0; main test EditMode QuitCodes'; t4=$caller_pid
wait_for 15 grep -q '^cli ' "$SIM_TREE"
sleep 4
cli=$(awk '$1 == "cli" { print $2 }' "$SIM_TREE")
kill -0 "$t4" 2>/dev/null && alive "$cli" || fail 'a run without a time limit was ended'
! grep -q 'did not end within' "$tmp/t4.out" || fail 'a run without a time limit was told it ended'
for pid in $(recorded_pids); do kill -KILL "$pid" 2>/dev/null || true; done   # the test ends its own hung editor
finish "$t4" || true
lock_free || fail 'the host lock stayed held after the hung editor was ended'
ok 'time limit: 0 = none (a hung editor is left alone until it is ended from the host itself)'
unset FFXU_UNITY_REMOTE_TIMEOUT FFXU_UNITY_REMOTE_KILL_GRACE

# A complete, passing results XML and an editor that then hung: the tests did finish, so the file is judged.
start "$tmp/t5.out" 'export FAKE_UNITY_HANG=1 FFXU_UNITY_REMOTE_TIMEOUT=3 FFXU_UNITY_REMOTE_KILL_GRACE=2; main test EditMode QuitCodes'; t5=$caller_pid
finish "$t5"; (( rc == 0 )) || fail "an editor that hung after writing its results came home as $rc"
grep -qF 'did not end within 3s' "$tmp/t5.out" || fail 'the hung editor was not ended at the limit'
grep -q 'result="Passed"' "$(sed -n 's/^EditMode results: //p' "$tmp/t5.out")" || fail 'the complete results were not judged'
ok 'time limit: an editor that hung after it wrote complete, passing results is a pass (judged by the file)'

session_has_no_editor() { ! ps -o args= -s "$1" 2>/dev/null | grep -qF -- '--output'; }
# The same class here. A local editor that wrote its results and did not exit held this checkout's editor lock for
# good on 2026-12-20 (12 minutes, ended by hand): its watchdog looked for a process named Unity, and the editor
# started through the CLI is not named so. It is found by its command line now, whatever its name.
start "$tmp/t6.out" 'export FAKE_UNITY_HANG=1 FFXU_UNITY_EXIT_GRACE=0; main test EditMode QuitCodes' local; t6=$caller_pid
wait_for 90 grep -qF 'has not exited after 0s; ending it' "$tmp/t6.out" || fail 'a local editor that hung after its results was not ended'
end_recorded   # the fake editor's helper, started before the editor was ended
finish "$t6"; (( rc == 0 )) || fail "a local editor that hung after writing its results came home as $rc"
grep -q 'result="Passed"' "$(sed -n 's/^EditMode results: //p' "$tmp/t6.out")" || fail 'the complete results were not judged (local)'
ok 'local hang: an editor that wrote its results and did not exit is ended by its command line (judged by the file)'
# One that TERM does not end is killed, which looks like the kernel's own kill (exit 137, no pass): this one is ours.
start "$tmp/t7.out" 'export FAKE_UNITY_HANG=1 FAKE_UNITY_IGNORE_TERM=1 FFXU_UNITY_EXIT_GRACE=0; main test EditMode QuitCodes' local; t7=$caller_pid
wait_for 90 grep -qF 'has not exited after 0s; ending it' "$tmp/t7.out" || fail 'a local editor that hung and ignores TERM was not ended'
wait_for 90 session_has_no_editor "$t7"   # two looks through /proc and a pause: 24 s at a load of 30
end_recorded
finish "$t7"; (( rc == 0 )) || fail "a local editor that the watchdog had to kill came home as $rc: $(tail -n 5 "$tmp/t7.out")"
ok 'local hang: one that ignores TERM is killed, and its complete results are still judged by the file'

# --- 4. The private display ---------------------------------------------------------------------------------------
: > "$SIM_XVFB"; : > "$SIM_DISPLAY"
run "$tmp/d1.out" 'main test EditMode QuitCodes'; (( rc == 0 )) || fail "a run with a private display returned $rc"
[[ $(tail -n 1 "$SIM_DISPLAY") == 'display :77' ]] || fail "the editor did not get the private display: $(tail -n 1 "$SIM_DISPLAY")"
(( $(wc -l < "$SIM_XVFB") == 1 )) || fail 'not exactly one Xvfb was started'
grep -qF -- '-displayfd 3 -screen 0 1920x1080x24 -nolisten tcp' "$SIM_XVFB" || fail 'Xvfb was not started as agreed'
xvfb=$(awk '{ print $2 }' "$SIM_XVFB")
alive "$xvfb" && fail 'the Xvfb outlived its run'
grep -qF 'private display :77 (Xvfb PID '"$xvfb"') for this run' "$tmp/d1.out" || fail 'the display is not said'
run "$tmp/d2.out" 'export FFXU_UNITY_REMOTE_DISPLAY=0; main test EditMode QuitCodes'; (( rc == 0 )) || fail "a run without a display returned $rc"
[[ $(tail -n 1 "$SIM_DISPLAY") == 'display unset' ]] || fail 'a display was given although FFXU_UNITY_REMOTE_DISPLAY=0'
(( $(wc -l < "$SIM_XVFB") == 1 )) || fail 'an Xvfb was started although FFXU_UNITY_REMOTE_DISPLAY=0'
run "$tmp/d3.out" 'export FAKE_XVFB_FAIL=1; main test EditMode QuitCodes'; (( rc == 0 )) || fail "a run whose Xvfb fails returned $rc"
grep -qF 'Xvfb did not start' "$tmp/d3.out" && [[ $(tail -n 1 "$SIM_DISPLAY") == 'display unset' ]] || fail 'a failing Xvfb is not said, or said to work'
# A host without Xvfb: a PATH with every program this machine has but that one, and the stand-ins on top.
mkdir -p "$tmp/nopath"
for d in $(tr ':' ' ' <<< "$PATH"); do
    for f in "$d"/*; do
        if [[ -x $f && ! -d $f && ${f##*/} != Xvfb && ! -e "$tmp/nopath/${f##*/}" ]]; then ln -s "$f" "$tmp/nopath/${f##*/}"; fi
    done
done
for t in ssh rsync unity; do ln -sf "$bin/$t" "$tmp/nopath/$t"; done
export SIM_NOPATH=$tmp/nopath
run "$tmp/d4.out" 'export PATH="$SIM_NOPATH"; main test EditMode QuitCodes'; (( rc == 0 )) || fail "a run on a host without Xvfb returned $rc"
grep -qF 'no Xvfb on this host' "$tmp/d4.out" && [[ $(tail -n 1 "$SIM_DISPLAY") == 'display unset' ]] || fail 'a missing Xvfb is not said'
ok 'display: a private Xvfb per run (displayfd, stopped after it); off, failing and missing are said, the editor still runs'

# --- 5. A crashed editor, and results XMLs nobody can judge, are a clear FAIL --------------------------------
run "$tmp/c1.out" 'export FAKE_UNITY_CRASH=1; main test EditMode QuitCodes'; (( rc == 139 )) || fail "a crashed editor came home as $rc"
for text in 'FAIL: the Unity editor crashed (the EditMode test on x-left)' 'Caught fatal signal - signo:11 code:1 errno:0 addr:0xe8' \
    '#2 0x00007f0000000002 in FFXU.Runtime.UI.OptionsPanel:.ctor ()' 'Unity process stopped with signal SIGSEGV.'; do
    grep -qF -- "$text" "$tmp/c1.out" || fail "the crash report lacks: $text"
done
session=$(sed -n 's/^Unity Editor output (remote x-left): //p' "$tmp/c1.out")
[[ -n $session && -s $session ]] || fail 'the session output of a remote test was not kept'
lock_free || fail 'the host lock stayed held after a crash'
run "$tmp/c2.out" 'export FAKE_UNITY_CRASH=1; main build linux64'; (( rc == 139 )) || fail "a crashed build came home as $rc"
for text in 'FAIL: the Unity editor crashed (BuildLinux64 on x-left)' 'Caught fatal signal - signo:11' '#1 0x00007f0000000001 in UnityEngine.Screen:GetDisplayLayout'; do
    grep -qF -- "$text" "$tmp/c2.out" || fail "the build's crash report lacks: $text"
done
run "$tmp/c3.out" 'export FAKE_UNITY_EMPTYXML=1; main test EditMode QuitCodes'
(( rc == 1 )) && grep -qF 'FAIL: the EditMode test on x-left wrote no results XML (missing or 0 bytes)' "$tmp/c3.out" || fail "a 0-byte XML came home as $rc"
run "$tmp/c4.out" 'export FAKE_UNITY_NOXML=1; main test EditMode QuitCodes'
(( rc == 1 )) && grep -qF 'FAIL: the EditMode test on x-left wrote no results XML' "$tmp/c4.out" || fail "a missing XML with the editor's exit 0 came home as $rc"
run "$tmp/c5.out" 'export FAKE_UNITY_HALFXML=1; main test EditMode QuitCodes'
(( rc == 1 )) && grep -qF 'FAIL: the EditMode test on x-left wrote an unfinished results XML' "$tmp/c5.out" || fail "an unfinished XML came home as $rc"
run "$tmp/c6.out" 'export FAKE_UNITY_FAILTESTS=1; main test EditMode QuitCodes'
(( rc == 3 )) || fail "a failing XML with the editor's exit 3 came home as $rc"
run "$tmp/c7.out" 'main test EditMode'; (( rc == 0 )) || fail "an unfiltered remote test returned $rc"
mapfile -d '' argv < "$SIM_ARGV"
[[ ${argv[*]} != *'--filter'* ]] || fail 'an unfiltered test was given --filter'
run "$tmp/c8.out" 'export FAKE_UNITY_NOXML=1; main test EditMode QuitCodes' local
(( rc == 1 )) && grep -qF 'FAIL: the EditMode test here wrote no results XML' "$tmp/c8.out" || fail "a local test without XML came home as $rc"
run "$tmp/c9.out" 'main test EditMode QuitCodes' local; (( rc == 0 )) || fail "a local test returned $rc"
# An editor that failed without crashing (a compile error's end) and wrote no results: one FAIL line, and the
# status it had is kept (review of B566: it came home as its status alone, with nothing that said FAIL).
run "$tmp/v-fail.out" 'export FAKE_UNITY_NOXML=1 FAKE_UNITY_EXIT=1; main test EditMode QuitCodes'
(( rc == 1 )) && [[ $(grep -c '^FAIL' "$tmp/v-fail.out") == 1 ]] && grep -qF 'FAIL: the EditMode test on x-left wrote no results XML' "$tmp/v-fail.out" \
    || fail "an editor that failed without a crash and wrote nothing (remote): rc=$rc, $(grep -c '^FAIL' "$tmp/v-fail.out") FAIL lines: $(grep '^FAIL' "$tmp/v-fail.out" | head -2)"
run "$tmp/v-fail-local.out" 'export FAKE_UNITY_NOXML=1 FAKE_UNITY_EXIT=1; main test EditMode QuitCodes' local
(( rc == 1 )) && [[ $(grep -c '^FAIL' "$tmp/v-fail-local.out") == 1 ]] && grep -qF 'FAIL: the EditMode test here wrote no results XML' "$tmp/v-fail-local.out" \
    || fail "an editor that failed without a crash and wrote nothing (local): rc=$rc, $(grep -c '^FAIL' "$tmp/v-fail-local.out") FAIL lines: $(grep '^FAIL' "$tmp/v-fail-local.out" | head -2)"
ok 'verdicts: a crash quotes the crash line and our frames (test and build); 0-byte, missing and unfinished XML = exit 1; local too; an editor that failed without a crash and wrote nothing: one FAIL line, its status kept'

# --- 7. Review of B566 ------------------------------------------------------------------------------------------------
# Another job takes the host's lock while this run syncs its project (between "seen free" and "taken"): the slots
# taken before the sync go back for the wait that follows, and are taken again after it.
mkdir -p "$tmp/holdafter"
cat > "$tmp/holdafter/rsync" <<'EOF'
#!/bin/bash
# The first sync call waits until the test says so: the moment for another job to take the host's lock.
if [[ ! -e $SIM_SYNCING ]]; then
    : > "$SIM_SYNCING"
    while [[ ! -e $SIM_GO ]]; do sleep 0.05; done
fi
exec "$FAKE_HOST_BIN/rsync" "$@"
EOF
chmod +x "$tmp/holdafter/rsync"
SIM_SYNCING=$tmp/syncing SIM_GO=$tmp/go   # the two signals between the sync and the test
export SIM_SYNCING SIM_GO
start "$tmp/w3.out" "export PATH=\"$tmp/holdafter:\$PATH\"; main test EditMode QuitCodes"; w3=$caller_pid
wait_for 20 exists "$SIM_SYNCING"
hold_host_lock 'late-lane: BuildLinux64 (PID 1, since 10:05)'
: > "$SIM_GO"
wait_for 20 grep -qF 'Waiting for the other Unity job on x-left (held by: late-lane' "$tmp/w3.out"
(( $(logged "$w3" acquired build.lock | wc -l) == 1 && $(logged "$w3" released build.lock | wc -l) == 1 \
    && $(logged "$w3" acquired unity.lock | wc -l) == 1 && $(logged "$w3" released unity.lock | wc -l) == 1 )) \
    || fail "slots taken before the sync are held while the run only waits for the host: $(logged "$w3" acquired build.lock | wc -l) taken, $(logged "$w3" released build.lock | wc -l) given back"
synced=$(grep -nF 'Remote project synced' "$tmp/w3.out" | head -1 | cut -d: -f1)
waiting=$(grep -nF 'Waiting for the other Unity job on x-left (held by: late-lane' "$tmp/w3.out" | head -1 | cut -d: -f1)
(( synced < waiting )) || fail "the wait ($waiting) did not come after the sync ($synced)"
release_host_lock
finish "$w3"; (( rc == 0 )) || fail "a run that found the host busy after its sync returned $rc: $(tail -c 400 "$tmp/w3.out")"
grep -q 'result="Passed"' "$(sed -n 's/^EditMode results: //p' "$tmp/w3.out")" || fail 'no passing XML after the wait that followed the sync'
grep -qF 'The editor lock on x-left is free after' "$tmp/w3.out" || fail 'the end of the wait is not said'
(( $(logged "$w3" acquired build.lock | wc -l) == 2 && $(logged "$w3" released build.lock | wc -l) == 2 \
    && $(logged "$w3" acquired unity.lock | wc -l) == 2 && $(logged "$w3" released unity.lock | wc -l) == 2 \
    && $(logged "$w3" acquired unity-host.lock | wc -l) == 2 && $(logged "$w3" released unity-host.lock | wc -l) == 2 )) \
    || fail "not two takes and two give-backs after the sync: $(grep -c "pid=$w3" "$log") lines of this caller in the history"
ok 'slots: given back when the host turns out busy after the project sync, taken again after the wait (2 of each, all given back)'

# The host's script fails after it started its display and its editor (its holder line cannot be written): the run
# is still ended, the display stopped, the lock free, and one FAIL line at home.
rm -f -- "$lock.holder"; mkdir -- "$lock.holder"
start "$tmp/x1.out" 'export FAKE_UNITY_NOXML=1 FAKE_UNITY_HANG=1; main test EditMode QuitCodes'; x1=$caller_pid
finish "$x1"
(( rc == 1 )) && grep -qF 'FAIL: the EditMode test on x-left wrote no results XML' "$tmp/x1.out" || fail "a host script that failed after it started its display came home as $rc: $(tail -c 300 "$tmp/x1.out")"
rmdir -- "$lock.holder"
grep -qF 'ending what is left of the run' "$tmp/x1.out" || fail 'the editor of a failed host script was not ended'
wait_for 5 all_dead || fail "the run of a failed host script outlived it: $(recorded_pids | tr '\n' ' ')"
lock_free || fail 'the host lock stayed held after its script failed'
# Its notes go to a pipe nobody reads (a caller that is gone): lost, and nothing more.
mkdir -p "$tmp/noerr"
cat > "$tmp/noerr/ssh" <<'EOF'
#!/bin/bash
# The editor's session has nobody to write its notes to; every other call is the stand-in's own.
if [[ ${2:-} == *unity-on-host* ]]; then exec "$FAKE_HOST_BIN/ssh" "$@" 2> >(exec true); fi
exec "$FAKE_HOST_BIN/ssh" "$@"
EOF
chmod +x "$tmp/noerr/ssh"
run "$tmp/x2.out" "export PATH=\"$tmp/noerr:\$PATH\"; main test EditMode QuitCodes"
(( rc == 0 )) && grep -q 'result="Passed"' "$(sed -n 's/^EditMode results: //p' "$tmp/x2.out")" || fail "a session whose notes nobody reads came home as $rc: $(tail -c 300 "$tmp/x2.out")"
alive "$(awk '$1 == "start" { print $2 }' "$SIM_XVFB" | tail -1)" && fail 'the Xvfb outlived a run whose notes nobody read'
ok 'host script: a failure of its own after the display started ends the run and stops the display (one FAIL line); notes nobody reads are only lost'

# A queue of lanes: seven times another job takes the lock in the race and holds it a moment. That is a race lost
# fairly each time (the wait before every try saw a holder), not a host that keeps saying 75 with nobody ahead.
mkdir -p "$tmp/racer"
cat > "$tmp/racer/flock" <<'EOF'
#!/bin/bash
# The host's flock: the first 7 exclusive tries on the editor lock lose to a rival job, which holds the lock for
# three seconds: the lane looks again through a login shell after a lost race, and it must still see the rival
# there (a loss counts only when the wait before the next try saw a holder). The rival has none of this session's
# pipes: one that kept the output pipe open held the lane itself until it was gone, and the lane never saw it
# holding. This machine's own slot locks go untouched.
if [[ $1 == --exclusive && $(readlink "/proc/$$/fd/9" 2>/dev/null || true) == */.unity-host.lock ]]; then
    n=$(cat "$SIM_RACES" 2>/dev/null || echo 0)
    if (( n < 7 )); then
        echo $((n + 1)) > "$SIM_RACES"
        ( exec 9>"$SIM_HOST_LOCK"; "$REAL_FLOCK" --exclusive 9; sleep 3 ) >/dev/null 2>&1 </dev/null &
        for ((i = 0; i < 100; i++)); do "$REAL_FLOCK" --shared --nonblock 9 2>/dev/null || break; sleep 0.01; done
        exit 1
    fi
fi
exec "$REAL_FLOCK" "$@"
EOF
chmod +x "$tmp/racer/flock"
: > "$SIM_CALLS"; : > "$tmp/races"
export SIM_RACES=$tmp/races SIM_HOST_LOCK=$lock
run "$tmp/q1.out" "export PATH=\"$tmp/racer:\$PATH\"; main test EditMode QuitCodes"
(( rc == 0 )) || fail "a lane that lost the race to a real holder seven times gave up: rc=$rc $(grep -F 'Kept losing' "$tmp/q1.out")"
(( $(session_tries) == 8 )) || fail "the editor was tried $(session_tries) times (8 expected)"
(( $(logged "$caller_pid" acquired build.lock | wc -l) == 8 && $(logged "$caller_pid" released build.lock | wc -l) == 8 )) \
    || fail 'a queued lane did not give back and take its slots once per try'
ok 'queue: a race lost to a real holder does not count toward the limit (7 losses after real waits, then the run)'

# A release runs this script inside the build slot it holds (FFXU_BUILD_LOCKED is handed down). With one slot on the
# machine, a script that gave that slot back and took a slot again would wait for its own caller for ever.
cat > "$tmp/i1.sh" <<'EOF'
export PATH="$SIM_LOSERACE:$PATH"
take_build_lock
env -u FFXU_UNITY_LIB_ONLY bash "$SIM_UNITY_SH" test EditMode QuitCodes &   # (the harness exports the library-only switch)
child=$!
echo "child $child"
wait "$child"
rc=$?
if ( exec 9>"$shared/.scratch/build.lock.1"; flock --exclusive --nonblock 9 ); then echo PARENT-LOST; else echo PARENT-HOLDS; fi
drop_build_lock
exit "$rc"
EOF
: > "$tmp/lost"; : > "$SIM_CALLS"   # the queue test's eight tries are not this run's
export SIM_CALLER_CODE=$tmp/i1.sh
start "$tmp/i1.out" '. "$SIM_CALLER_CODE"'; i1=$caller_pid
end=$((SECONDS + 60))
while kill -0 "$i1" 2>/dev/null && (( SECONDS < end )); do sleep 0.1; done
kill -0 "$i1" 2>/dev/null && fail 'a script inside its caller'"'"'s only build slot waited for that slot after a lost race'
finish "$i1"
(( rc == 0 )) && grep -q 'result="Passed"' "$(sed -n 's/^EditMode results: //p' "$tmp/i1.out")" || fail "a run inside a handed-down build slot returned $rc: $(tail -c 400 "$tmp/i1.out")"
grep -qF 'PARENT-HOLDS' "$tmp/i1.out" || fail 'the caller lost its build slot while its script ran'
child=$(sed -n 's/^child //p' "$tmp/i1.out")
(( $(logged "$child" acquired build.lock | wc -l) == 0 )) || fail 'the script took a build slot of its own behind its caller'"'"'s'
(( $(session_tries) == 3 )) || fail "the two lost races did not happen (the editor was tried $(session_tries) times, 3 expected)"
ok 'handed-down slot: a script run inside its caller'"'"'s build slot keeps it through lost races and takes none of its own'

# --- Whole run: every slot taken was given back, nothing of the runs is left, the host lock is free ----------------
for pid in "${started[@]}"; do
    [[ $pid != "$t2" ]] || continue   # SIGKILL runs no trap: its slot went with its process (the runs after it prove it)
    a=$(logged "$pid" acquired build.lock | wc -l); r=$(logged "$pid" released build.lock | wc -l)
    (( a == r )) || fail "caller $pid took $a build slot(s) and gave back $r"
    a=$(logged "$pid" acquired unity.lock | wc -l); r=$(logged "$pid" released unity.lock | wc -l)
    (( a == r )) || fail "caller $pid took $a Unity slot(s) and gave back $r"
done
end_recorded
kill "$unrelated" 2>/dev/null || true; wait "$unrelated" 2>/dev/null || true
lock_free || fail 'the host lock is not free at the end'
[[ -z $(ls "$co/.scratch"/fetch-results.* 2>/dev/null) ]] || fail 'a results fetch folder was left behind'
echo "unity remote guards test: PASS (settings, slots while waiting and after the sync, lost race and a queue of lanes, time limit, display, crash and XML verdicts, a host script that fails or cannot write, a handed-down slot; real slot functions, $sim_shell as the login shell)"
