#!/usr/bin/env bash
# Unit tests for the release's check list and end-of-release table (lane B500): one place decides a check's final
# state (PASS, WARN or FAIL, in $keep/NAME.state), and both the check's summary verdict line and the end table read
# it. A menu-open failure that menu_open_verdict confirms as a timing flake is a WARN in the table with the same
# short reason, never the player log's FAIL line; a real failure stays a FAIL; the late-save check (save-editor,
# developer save 108) is in the checks list and in the table.
# run_check, menu_open_verdict, the state helpers and the table are sourced from the script (as
# test_release_menu_open.sh does); tools/test-box.sh (not published) is a stand-in, so no box, player or build lock is touched.
set -euo pipefail
repo=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)
release=$repo/tools/release.sh
for f in check_result_lines check_has_verdict set_check_state check_state check_summary_verdict check_table_result \
        print_check_table menu_open_verdict run_check; do
    eval "$(sed -n "/^$f()/,/^}/p" "$release")"
done
for f in check_has_verdict set_check_state check_state check_summary_verdict check_table_result print_check_table; do
    [[ $(type -t "$f") == function ]] || { echo "$f not found in tools/release.sh" >&2; exit 1; }
done
eval "$(sed -n '/^checks=(/,/^)/p' "$release")"
[[ ${#checks[@]} -ge 1 ]] || { echo 'checks=() not found in tools/release.sh' >&2; exit 1; }
all_checks=("${checks[@]}")

tmp=$(mktemp -d)
trap 'rm -rf -- "$tmp"' EXIT
work=$tmp/repo
mkdir -p "$work/tools" "$tmp/logs"
cp "$repo/tools/log-scan.py" "$work/tools/"

# The stand-in for tools/test-box.sh (not published), like test_release_menu_open.sh's: one word per call on a box ($FAKE_XBOSS,
# $FAKE_XLEFT; the last word repeats): pass, timing, fail, idle, crash, silent. A save-editor run answers pass/fail by
# its own args (the pc-menu plan words don't apply to it).
cat > "$work/tools/test-box.sh (not published)" <<'EOF'
#!/usr/bin/env bash
set -u
printf '%s\n' "$*" >> "$FAKE_CALLS"
[[ ${1:-} == --host && ${3:-} == run ]] || { echo 'stand-in testbox.sh: expected: --host BOX run ...' >&2; exit 2; }
host=$2
shift 3
while [[ ${1:-} != -- ]]; do
    case $1 in
        --timeout) shift 2 ;;
        *) shift ;;
    esac
done
shift
is_save_editor=0
for a in "$@"; do [[ $a == --selftest-save-editor-attributes ]] && is_save_editor=1; done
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

{
    echo 'Processor: stand-in (no box was touched)'
    if [[ $is_save_editor == 1 ]]; then
        case $step in
            pass) echo 'ffx selftest save-editor-attributes: waiting: save reload'
                  echo 'ffx selftest save-editor-attributes: PASS (Strength 55, attributes window, saved and reloaded)' ;;
            fail) echo 'ffx selftest save-editor-attributes: FAIL (base Strength 15, want 55)'; code=1 ;;
            crash) code=139 ;;
            silent) echo 'ffx selftest save-editor-attributes: started' ;;
            *) echo 'ffx selftest save-editor-attributes: PASS (Strength 55, attributes window, saved and reloaded)' ;;
        esac
    else
        case $step in
            pass) open_lines 3.21 1.17 pass pass; echo 'ffx selftest: PASS (pc-menu-bench: gates)' ;;
            timing) open_lines 6.42 0.31 fail pass; echo 'ffx selftest: FAIL (pc-menu-bench: open_cold menu_ms=6.42>6.0)'; code=1 ;;
            fail) open_lines 6.05 1.20 fail pass; echo 'ffx selftest: FAIL (pc-menu-bench: open_cold menu_ms=6.05>6.0)'; code=1 ;;
            idle)
                echo 'ffx pc-menu idle_warm: frames=120 heap=8300_B gc=0 ui_ms=0.412 menu_B=8200 ref_B=100 gate=fail'
                echo 'ffx selftest: FAIL (pc-menu-bench: idle_warm menu_B=8200 gc=0 ui_ms=0.412)'
                code=1 ;;
            crash) code=139 ;;
            silent) echo 'ffx pc-menu bench: started' ;;
            *) echo "stand-in testbox.sh: unknown step $step" >&2; exit 99 ;;
        esac
    fi
} > "$log"
if [[ $host == local-box && -n ${FAKE_NOTE:-} ]]; then echo "$FAKE_NOTE"; fi
echo 'Player on the box: synced from abc1234'
echo "$host run .scratch/stand-in-$n exit $code"
echo "Log: $log"
exit "$code"
EOF
chmod +x "$work/tools/test-box.sh (not published)"
cd "$work"

export FAKE_CALLS=$tmp/calls FAKE_LOGS=$tmp/logs
n=000 keep=$work/.scratch/release-$n log=$work/.scratch/release-$n.log
pargs="--selftest-pc-menu-bench --devsave=7 --language=en --assume-focus --pc-menu-gate-ms=6"
save_args="--selftest-save-editor-attributes --devsave=108 --mods --language=en --assume-focus"
hosts=(test-box local-box)
busy=0
localbox_busy() {
    if (( busy )); then echo 'local-box 1m load 17.42 >= 16'; return 0; fi
    return 1
}
fail() {
    printf 'FAIL %s\n   status %s\n   state:\n%s\n   summary:\n%s\n   table:\n%s\n' \
        "$*" "${status:-?}" "$(cat -- "$keep/menu-open.state" "$keep/save-editor.state" 2>/dev/null || true)" \
        "$(cat -- "$keep"/*.summary 2>/dev/null || true)" "${table:-}" >&2
    exit 1
}

# run <name> <host> <plan on that box> [<other box's plan>]: one check through run_check, started and waited on as
# the release starts its checks. Sets status, summary, rel, flakes, state.
run() {
    local name=$1 host=$2 pid
    if [[ $host == local-box ]]; then export FAKE_XBOSS=$3 FAKE_XLEFT=${4:-pass}; else export FAKE_XLEFT=$3 FAKE_XBOSS=${4:-pass}; fi
    rm -rf -- "$keep" "$log"; mkdir -p "$keep"
    rm -f -- "$FAKE_CALLS"
    status=0
    run_check "$name" "$host" "$args" > "$tmp/run.out" 2>&1 &
    pid=$!
    wait "$pid" || status=$?
    summary=$(cat "$keep/$name.summary" 2>/dev/null || true)
    flakes=$(cat "$keep/flakes.txt" 2>/dev/null || true)
    ref=$(cat "$keep/$name.secs" 2>/dev/null || true)
    rel=$(cat "$log" 2>/dev/null || true)
    state=$(cat "$keep/$name.state" 2>/dev/null || true)
}
# table <check entry>...: print_check_table over the given "name|host|args" checks, one per line in $table
table() {
    checks=("$@"); times=(); table=""
    table=$(print_check_table)
}
table_line() { printf '%s\n' "$table" | grep -F -- "$1" || true; }

# 1. the checks list: save-editor (developer save 108, the late-save check) is there, once, with the brief's args
count=0 host_seen=""
for c in "${all_checks[@]}"; do
    IFS='|' read -r name host a <<<"$c"
    [[ $name == save-editor ]] || continue
    count=$((count + 1)); host_seen=$host
    [[ -n $host && $a == "$save_args" ]] || fail "case 1: save-editor entry is '$c', want the brief's args: $save_args"
done
[[ $count == 1 ]] || fail "case 1: save-editor appears $count times in the checks list, want 1"
[[ $host_seen == local-box || $host_seen == test-box ]] || fail "case 1: save-editor host '$host_seen' is not a test box"
save_host=$host_seen

# 2. the table after a confirmed timing flake: WARN with the verdict's short reason, never the FAIL line
args=$pargs
run menu-open local-box timing pass
[[ $status == 0 ]] || fail "case 2: rc $status, want 0"
want_reason='local-box open gate failed twice; confirmed on test-box --exclusive: PASS, cold 3.21 ms, warm 1.17 ms'
[[ $state == "WARN|$want_reason" ]] || fail "case 2: state is '$state', want WARN|$want_reason"
grep -q -F -- "-- menu-open: WARN ($want_reason)" <<< "$summary" || fail "case 2: the summary's WARN line"
grep -q -F -- "$summary" <<< "$rel" || fail "case 2: the summary ends the release log"
table "menu-open|local-box|$pargs"
grep -q -F -- "   menu-open WARN ($want_reason)" <<< "$table" || fail "case 2: the table must show WARN with the same reason"
if grep -F -- 'menu-open' <<< "$table" | grep -q -F -- 'FAIL'; then fail "case 2: the table shows FAIL for a WARN'd check"; fi
grep -q -F -- "   menu-open WARN ($want_reason)" "$log" || fail "case 2: the table is written to the release log"

# 2b. the busy (report-only) WARN: the same agreement, with its own short reason
busy=1
run menu-open local-box timing pass
[[ $status == 0 ]] || fail "case 2b: rc $status, want 0"
want_reason='report-only: local-box 1m load 17.42 >= 16; confirm on test-box --exclusive'
[[ $state == "WARN|$want_reason" ]] || fail "case 2b: state is '$state'"
grep -q -F -- "-- menu-open: WARN ($want_reason)" <<< "$summary" || fail "case 2b: the summary's WARN line"
table "menu-open|local-box|$pargs"
grep -q -F -- "   menu-open WARN ($want_reason)" <<< "$table" || fail "case 2b: the table's WARN line"
busy=0

# 3. a real failure stays FAIL in the table (not WARN)
run menu-open local-box idle pass
[[ $status == 1 ]] || fail "case 3 (idle): rc $status, want 1"
[[ $state == 'FAIL|' ]] || fail "case 3 (idle): state is '$state', want FAIL|"
table "menu-open|local-box|$pargs"
grep -q -F -- '   menu-open ffx selftest: FAIL (pc-menu-bench: idle_warm menu_B=8200 gc=0 ui_ms=0.412)' <<< "$table" \
    || fail "case 3 (idle): the table shows the check's FAIL line"
if grep -F -- 'menu-open' <<< "$table" | grep -q -F -- 'WARN'; then fail "case 3 (idle): a real failure must not show WARN"; fi

# 3b. the confirm fails on test-box: the verdict's FAIL reason is the table's line too
run menu-open local-box timing fail
[[ $status == 1 ]] || fail "case 3b: rc $status, want 1"
want_reason='local-box open gate failed twice; not confirmed on test-box --exclusive: FAIL (pc-menu-bench: open_cold menu_ms=6.05>6.0)'
[[ $state == "FAIL|$want_reason" ]] || fail "case 3b: state is '$state'"
grep -q -F -- "-- menu-open: FAIL ($want_reason): the release fails" <<< "$summary" || fail "case 3b: the summary's FAIL line"
table "menu-open|local-box|$pargs"
grep -q -F -- "   menu-open FAIL ($want_reason)" <<< "$table" || fail "case 3b: the table shows the verdict's FAIL reason"
if grep -F -- 'menu-open' <<< "$table" | grep -q -F -- 'WARN'; then fail "case 3b: no WARN on a failed confirm"; fi

# 3c. a failing save-editor check (a crash, no result line) is a FAIL in the table too
args=$save_args
run save-editor "$save_host" crash pass
[[ $status != 0 ]] || fail "case 3c: rc $status, want a failure"
[[ $state == 'FAIL|' ]] || fail "case 3c: state is '$state'"
table "save-editor|$save_host|$save_args"
grep -q -F -- 'save-editor FAIL' <<< "$table" || fail "case 3c: the table shows save-editor as FAIL"

# 3d. a save-editor run that says FAIL in its named verdict line (exit 0 or not) is a FAIL, with its line in the table
run save-editor "$save_host" fail pass
[[ $status != 0 ]] || fail "case 3d: rc $status, want a failure"
[[ $state == 'FAIL|' ]] || fail "case 3d: state is '$state', want FAIL|"
grep -q -F -- 'ffx selftest save-editor-attributes: FAIL (base Strength 15, want 55)' <<< "$summary" \
    || fail "case 3d: the summary has the save-editor FAIL line"
table "save-editor|$save_host|$save_args"
grep -q -F -- '   save-editor ffx selftest save-editor-attributes: FAIL (base Strength 15, want 55)' <<< "$table" \
    || fail "case 3d: the table shows the save-editor FAIL line"

# 4. the new check passes on its named verdict line (ffx selftest save-editor-attributes: PASS, not the standard
#    ffx selftest: PASS), appears in the table over the whole real checks list, with its result line
args=$save_args
run save-editor "$save_host" pass pass
[[ $status == 0 ]] || fail "case 4: rc $status, want 0"
[[ $state == 'PASS|' ]] || fail "case 4: state is '$state', want PASS|"
grep -q -F -- 'ffx selftest save-editor-attributes: PASS (Strength 55, attributes window, saved and reloaded)' <<< "$summary" \
    || fail "case 4: the save-editor PASS line is in the summary"
table_checks=("${all_checks[@]}")
for c in "${table_checks[@]}"; do
    IFS='|' read -r name host a <<<"$c"
    [[ $name == save-editor ]] && continue
    printf 'ffx selftest: PASS (stand-in: %s)\n' "$name" > "$keep/$name.log"
    printf 'PASS|\n' > "$keep/$name.state"
    printf '1\n' > "$keep/$name.secs"
done
table "${table_checks[@]}"
grep -q -F -- '   save-editor ffx selftest save-editor-attributes: PASS (Strength 55' <<< "$table" \
    || fail "case 4: the save-editor PASS line is in the table"
for c in "${table_checks[@]}"; do
    IFS='|' read -r name host a <<<"$c"
    grep -q -F -- "   $(printf '%-9s' "$name")" <<< "$table" || fail "case 4: check $name is missing from the table"
done

printf 'release checks table test: PASS (5 cases)\n'
