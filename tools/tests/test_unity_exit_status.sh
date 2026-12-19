#!/usr/bin/env bash
# Unit tests for the exit status of tools/unity.sh (lane B566), on the simulated host of
# tools/tests/lib_unity_fake_host.sh with this machine's real slot functions (in the temporary checkout).
# A run that succeeded must exit 0, from this machine or from a remote editor host. Under `set -e` a
# `[[ ... ]] && command` list that is the last command of a function or branch makes the whole run fail
# whenever its condition is false: a build that succeeded came home as 1. So:
#   1. every success path ends with exit 0, called as a script's last command (set -e on) and as
#      `main ... || rc=$?` (set -e off inside, as the tests and library users call it);
#   2. tools/tests/and_tail_scan.py finds no such list in tools/unity.sh and tools/release.sh;
#   3. the scan itself is right on a file of known good and bad shapes.
set -euo pipefail
export FAKE_HOST_REAL_LOCKS=1 FFXU_BUILD_SLOTS=1
orig_path=$PATH   # the harness puts its stand-ins first on the PATH: a second harness (section 4) must not take them for the real commands
. "$(dirname -- "${BASH_SOURCE[0]}")/lib_unity_fake_host.sh"
scan=$repo/tools/tests/and_tail_scan.py

# --- 1. Success paths -------------------------------------------------------------------------------------------
local_rows=(
    'main check'
    'export FFXU_UNITY_CHECK_MODE=editor FFXU_UNITY_MIRROR=0; main check'
    'main build linux64'
    'main build linux64 --full'
    'main build win64'
    'main test EditMode QuitCodes'
    'main test EditMode'
    'main csproj'
    'main settings'
)
remote_rows=(
    'main check'
    'main build linux64'
    'main build linux64 --full'
    'main test EditMode QuitCodes'
    'main test EditMode'
    'main csproj'
    'main settings'
)
n=0
run() { start "$1" "$2" "${3:-}"; finish "$caller_pid"; }
must_exit_zero() {   # $1 = local (or empty), $2 = the call
    local where=$1 call=$2 out
    n=$((n + 1)); out=$tmp/exit-$n.out
    run "$out" "$call" "$where"; (( rc == 0 )) || fail "'$call' ($where) ended the script with $rc: $(tail -c 300 "$out")"
    if grep -q '^FAIL' "$out"; then fail "'$call' ($where) says FAIL and exits 0: $(grep '^FAIL' "$out" | head -1)"; fi
    n=$((n + 1)); out=$tmp/exit-$n.out
    run "$out" "rc2=0; $call || rc2=\$?; exit \$rc2" "$where"
    (( rc == 0 )) || fail "'$call' ($where) returned $rc to a \`main ... || rc=\$?\` caller: $(tail -c 300 "$out")"
}
for row in "${local_rows[@]}"; do must_exit_zero local "$row"; done
ok "local: exit 0 from ${#local_rows[@]} success paths, as a script's last command and called with \`|| rc=\$?\`"
for row in "${remote_rows[@]}"; do must_exit_zero '' "$row"; done
ok "remote: exit 0 from ${#remote_rows[@]} success paths, as a script's last command and called with \`|| rc=\$?\`"
[[ -x $co/.build/player/linux64/FFXUnity.x86_64 ]] || fail 'the remote build did not bring the player home'

# --- 2. The two scripts have no such list ------------------------------------------------------------------------
if ! out=$(python3 -I "$scan" "$repo/tools/unity.sh" "$repo/tools/release.sh" 2>&1); then
    fail "a \`cond && command\` list ends a function or a branch (it fails the run when its condition is false):
$out"
fi
ok 'tools/unity.sh and tools/release.sh: no cond && command list ends a function or a branch (and_tail_scan.py)'

# --- 3. The scan knows the shapes ---------------------------------------------------------------------------------
cat > "$tmp/shapes.sh" <<'EOF'
#!/usr/bin/env bash
set -euo pipefail
bad_function() {
    local x=""
    [[ -n $x ]] && do_thing   # BAD
}
good_function() {
    local x=""
    [[ -n $x ]] && do_thing
    return 0
}
also_good() {
    [[ -n $x ]] && do_thing || true
    [[ -n $x ]] && return 0
    return 1
}
bad_if() {
    if [[ -n $x ]]; then
        [[ -d $x ]] && cd "$x"   # BAD
    fi
}
bad_if_one_line() {
    if [[ -n $x ]]; then [[ -d $x ]] && cd "$x"; fi   # BAD
}
good_if() {
    if [[ -n $x ]]; then
        [[ -d $x ]] && cd "$x"
        echo here
    fi
}
bad_else() {
    if [[ -n $x ]]; then
        echo a
    else
        [[ -d $x ]] && cd "$x"   # BAD
    fi
}
bad_loop() {
    for f in a b; do
        [[ -f $f ]] && rm "$f"   # BAD
    done
}
bad_case() {
    case $1 in
        a) [[ -n $2 ]] && shift ;;   # BAD
    esac
}
# A list read as bash reads it (review of B566): it goes on with the next line after `&&`, and a word is a word.
bad_after_and() {
    [[ -n $x ]] &&   # BAD
        do_thing
}
bad_word_value() {
    [[ -n $x ]] && exitcode=1   # BAD
}
bad_group_tail() {
    [[ -n $x ]] && {   # BAD
        do_thing
    }
}
bad_if_tail() {
    [[ -n $x ]] && if [[ -d $x ]]; then   # BAD
        cd "$x"
    fi
}
bad_subshell_whole() {
    ( [[ -n $x ]] && do_thing )   # BAD
}
good_word_prefix() {
    [[ -n $x ]] && do_thing
    filter_args=(a b)
    echo ok
}
good_quoted() {
    echo "a && b && c"
}
good_background() {
    [[ -n $x ]] && do_thing &
    wait
}
good_group_tail_mid() {
    [[ -n $x ]] && {
        do_thing
    }
    echo ok
}
good_brace_whole_mid() {
    { [[ -n $x ]] && do_thing; }
    echo ok
}
bad_function_one_line() { [[ -n $x ]] && do_thing; }   # BAD
bad_case_one_line() { case $1 in a) [[ -n $2 ]] && shift ;; esac; }   # BAD
bad_subshell_function() ( [[ -n $x ]] && do_thing )   # BAD
bad_case_end_next_line() {
    case $1 in
        a) [[ -n $2 ]] && shift   # BAD
        ;;
    esac
}
good_function_one_line() { [[ -n $x ]] && do_thing; return 0; }
good_case_one_line() { case $1 in a) [[ -n $2 ]] && shift ;; esac; return 0; }
good_loop_then_command() {
    for f in a b; do
        [[ -f $f ]] && rm "$f"
    done
    return 0
}
good_if_one_line() {
    if [[ -n $x ]]; then [[ -d $x ]] && cd "$x"; echo here; fi
    return 0
}
good_if_condition() {
    if [[ -n $x ]] && [[ -d $x ]]; then
        cd "$x"
    fi
    return 0
}
cat <<'EOF_TEXT'
    [[ -n $x ]] && do_thing
EOF_TEXT
# [[ -n $x ]] && do_thing
[[ -n $x ]] && do_thing
EOF
out=$(python3 -I "$scan" "$tmp/shapes.sh" 2>&1) && fail 'the scan found nothing in the shapes file'
want=$(grep -n '# BAD$' "$tmp/shapes.sh" | cut -d: -f1 | sort -n | tr '\n' ' ')
got=$(printf '%s\n' "$out" | sed -E 's/^.*shapes\.sh:([0-9]+):.*/\1/' | sort -n | uniq | tr '\n' ' ')
[[ $got == "$want" ]] || fail "the scan flags '$got' in the shapes file, the bad lines are '$want'
$out"
(( $(wc -w <<< "$want") == 15 )) || fail "the shapes file changed: $(wc -w <<< "$want") bad shapes, 15 expected"
ok 'and_tail_scan.py: flags the 15 bad shapes (function, if, one-line if, else, loop, case, a case arm that ends on the next line, after &&, a word value, group and if tails, a whole subshell, one-line function, case and subshell function) and none of the good ones'

# --- 4. Planted in the real scripts, each way: the scan names the planted line, and the bug is the real one ----------
plant_before() {   # $1 = file, $2 = text that starts the place, $3 = a regex for the first line after it, $4 = the line(s) put before that one
    PLANT_TEXT=$4 awk -v a="$2" -v c="$3" 'index($0, a) { on = 1 } on && $0 ~ c { n = split(ENVIRON["PLANT_TEXT"], add, "\n"); for (i = 1; i <= n; i++) print add[i]; on = 0 }
        { print }' "$1" > "$1.planted" || return 1
    mv -- "$1.planted" "$1"
}
planted_list='[[ -n ${FFXU_PLANTED:-} ]] && echo PLANTED'
mkdir -p "$tmp/planted"
cp "$repo/tools/unity.sh" "$tmp/planted/unity.sh"; cp "$repo/tools/release.sh" "$tmp/planted/release.sh"
# The two bugs the lead found live (the end of a case arm of main, the end of a function main calls as a plain
# statement), a list that goes on over two lines at a function's end, and the same list where it does no harm.
plant_before "$tmp/planted/unity.sh" '        settings)' '^            ;;$' "            $planted_list-case"
plant_before "$tmp/planted/unity.sh" 'remote_fetch_results() {' '^}$' "    $planted_list-function"
plant_before "$tmp/planted/unity.sh" 'remote_lock_file() {' '^}$' "    $planted_list-continued \\
        -n"
plant_before "$tmp/planted/unity.sh" 'remote_dir() {' '^    dir=' "    $planted_list-mid"
plant_before "$tmp/planted/release.sh" 'summary() {' '^}$' "    $planted_list-release"
for name in case function continued mid; do grep -q "PLANTED-$name" "$tmp/planted/unity.sh" || fail "the $name list was not planted"; done
grep -q 'PLANTED-release' "$tmp/planted/release.sh" || fail 'the release.sh list was not planted'
out=$(python3 -I "$scan" "$tmp/planted/unity.sh" "$tmp/planted/release.sh" 2>&1) && fail 'the scan saw none of the lists planted in the real scripts'
(( $(printf '%s\n' "$out" | grep -c 'PLANTED-') == 4 )) || fail "the scan named $(printf '%s\n' "$out" | grep -c 'PLANTED-') of the 4 bad planted lists:
$out"
! printf '%s\n' "$out" | grep -q 'PLANTED-mid' || fail "the scan named the harmless (mid-function) list:
$out"
printf '%s\n' "$out" | grep -q 'PLANTED-continued' || fail "the list that goes on over two lines is not named where it starts:
$out"
ok 'planted in copies of the real scripts: the end of a case arm of main, the end of a function, a list over two lines, a function of release.sh: all 4 named; mid-function is not'
# And the bug is the real one: with that list at the end of remote_fetch_results, a test that passed comes home as 1.
cp "$repo/tools/unity.sh" "$tmp/planted/bug.sh"
plant_before "$tmp/planted/bug.sh" 'remote_fetch_results() {' '^}$' "    $planted_list-function"
out=$(python3 -I "$scan" "$tmp/planted/bug.sh" 2>&1) && fail 'the scan saw nothing in the copy with the bug'
grep -q 'PLANTED-function' <<< "$out" || fail "the scan named another line than the planted one:
$out"
(
    export PATH="$orig_path" FAKE_HOST_UNITY_SH="$tmp/planted/bug.sh" FAKE_HOST_CHECKOUT=planted   # a second harness, on the real commands
    . "$repo/tools/tests/lib_unity_fake_host.sh"
    run "$tmp/p.out" 'main test EditMode QuitCodes'
    (( rc == 1 )) || exit 1
    grep -q 'result="Passed"' "$(sed -n 's/^EditMode results: //p' "$tmp/p.out")" || exit 1
) || fail 'a cond && cmd list at the end of a function did not turn a passing test into exit 1 (the scan would guard nothing)'
ok 'the bug is real: the planted list turns a passing remote test into exit 1; the scan names its line'

# --- Nothing is left ---------------------------------------------------------------------------------------------
lock_free || fail 'the host lock is not free at the end'
end_recorded
echo "unity exit status test: PASS (${#local_rows[@]} local + ${#remote_rows[@]} remote success paths exit 0, and-tail scan clean, scan shapes; $sim_shell as the login shell)"
