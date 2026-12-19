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
ok 'and_tail_scan.py: flags the 6 bad shapes (function, if, one-line if, else, loop, case) and none of the good ones'

# --- Nothing is left ---------------------------------------------------------------------------------------------
lock_free || fail 'the host lock is not free at the end'
end_recorded
echo "unity exit status test: PASS (${#local_rows[@]} local + ${#remote_rows[@]} remote success paths exit 0, and-tail scan clean, scan shapes; $sim_shell as the login shell)"
