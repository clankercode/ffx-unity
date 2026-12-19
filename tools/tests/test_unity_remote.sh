#!/usr/bin/env bash
# Unit tests for tools/unity.sh's remote editor host (lane B556, FFXU_UNITY_HOST). No network, no box, no editor.
# The real script runs from a copy in a temporary checkout, with ssh, rsync and unity on PATH replaced by a simulated
# host: the ssh stub does what the real one does at the heart of it (joins the arguments with spaces and hands the
# line to a fresh shell), the rsync stub maps test-box:/path onto a local folder, the fake unity writes the log, results
# and player a real one would. The lock is a real flock. Break the quoting, the host lock or a verdict, and a section
# below fails. The simulated login shell is zsh where it is installed (test-box's shell), else bash.
set -euo pipefail
export LC_ALL=C
repo=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)
real_rsync=$(command -v rsync)
sim_shell=$(command -v zsh || command -v bash)
tmp=$(mktemp -d)
co=$tmp/co/testbox-builds            # the simulated checkout; the tools under test are copied into it, so every path the
ut=$co/tools                        # script derives (project, scratch, the shared tree) stays inside $tmp
hostroot=$tmp/host                  # the simulated host's file system
base=$hostroot/data/shared          # FFXU_XLEFT_BASE there
rdir=$base/ffxu-runs/testbox-builds   # its run folder for this checkout
lock=$base/ffxu-runs/.unity-host.lock
bin=$tmp/bin
started=() holder_pid="" rc=0 caller_pid=""
cleanup() {
    local pid
    for pid in ${started[@]+"${started[@]}"}; do kill -KILL -- "-$pid" 2>/dev/null || true; done
    [[ -n $holder_pid ]] && { kill "$holder_pid" 2>/dev/null || true; wait "$holder_pid" 2>/dev/null || true; }
    rm -rf -- "$tmp"
}
trap cleanup EXIT
trap 'cleanup; exit 130' INT TERM   # a killed run leaves nothing behind either
p=$co/unity/FFXUnity
mkdir -p "$ut" "$bin" "$co/.scratch"
mkdir -p "$p/Assets/Sub" "$p/Assets/FFXU/Plugins/Linux/x86_64" "$p/Library" "$p/Temp" "$p/Logs" "$p/UserSettings" \
    "$p/obj" "$p/Packages" "$p/ProjectSettings" "$p/sub"
cp "$repo/tools/unity.sh" "$repo/tools/shared.sh" "$ut/"
export PATH="$bin:$PATH" REAL_RSYNC=$real_rsync SIM_HOSTROOT=$hostroot SIM_SHELL=$sim_shell
export SIM_CALLS=$tmp/calls SIM_RSYNC=$tmp/rsync-calls SIM_ARGV=$tmp/argv SIM_TIMES=$tmp/times FAKE_UNITY_SLEEP=0.4
: > "$SIM_CALLS"; : > "$SIM_RSYNC"; : > "$SIM_TIMES"

# --- the simulated host ------------------------------------------------------------------------------------------
cat > "$bin/ssh" <<'EOF'
#!/usr/bin/env bash
# ssh joins its command arguments with spaces, and the host's login shell parses that line again: the same here,
# on this machine. Any host but test-box is unreachable.
set -euo pipefail
while [[ $# -gt 0 && $1 != test-box && $1 != nowhere ]]; do shift; done
[[ $# -gt 0 ]] || { echo 'ssh stub: no host' >&2; exit 99; }
printf 'ssh %s\n' "$*" >> "$SIM_CALLS"
[[ $1 == test-box ]] || { echo "ssh: Could not resolve hostname $1: Name or service not known" >&2; exit 255; }
shift
exec "$SIM_SHELL" -c "$*"
EOF
cat > "$bin/rsync" <<'EOF'
#!/usr/bin/env bash
# rsync to the simulated host: test-box:/path is a local folder. The -e option is recorded (it must never be able to
# prompt), and so is every mapped command line.
set -euo pipefail
args=()
while [[ $# -gt 0 ]]; do
    case $1 in
        -e) printf 'rsync -e %s\n' "$2" >> "$SIM_RSYNC"; shift 2 ;;
        test-box:*) path=${1#test-box:}; [[ $path == "$SIM_HOSTROOT"/* ]] || path="$SIM_HOSTROOT$path"; args+=("$path"); shift ;;
        *:*) echo "rsync: connection unexpectedly closed" >&2; exit 255 ;;
        *) args+=("$1"); shift ;;
    esac
done
printf 'rsync %s\n' "${args[*]}" >> "$SIM_RSYNC"
exec "$REAL_RSYNC" "${args[@]}"
EOF
cat > "$bin/unity" <<'EOF'
#!/usr/bin/env bash
# The simulated editor CLI. It records its arguments and when it ran, then does what FAKE_UNITY_* says; by default it
# succeeds the way the real one would.
set -euo pipefail
printf '%s\0' "$@" > "$SIM_ARGV"
echo "start $$ $(date +%s.%N) sleep=${FAKE_UNITY_SLEEP:-0}" >> "$SIM_TIMES"
trap 'echo "end $$ $(date +%s.%N)" >> "$SIM_TIMES"' EXIT
sleep "${FAKE_UNITY_SLEEP:-0}"
log="" out="" method="" prev=""
for a in "$@"; do
    case $prev in --log-file) log=$a ;; --output) out=$a ;; -executeMethod) method=${a#FFXU.Editor.BuildChecks.} ;; esac
    prev=$a
done
case ${1:-} in
    run)
        case $method in
            CompileAll) marker='compile ok' ;;
            BuildLinux64) marker='build linux64: Succeeded (0 errors)' ;;
            BuildWindows64) marker='build win64: Succeeded' ;;
            GenerateProjectFiles) marker='generated project files' ;;
            *) marker='settings: mono' ;;
        esac
        if [[ -n $log && -z ${FAKE_UNITY_NOLOG:-} ]]; then
            printf 'fake unity run: %s\n' "$method" > "$log"
            [[ -z ${FAKE_UNITY_CS:-} ]] || printf "/p/Assets/a.cs(3,7): error CS0103: The name 'y' does not exist\n" >> "$log"
            [[ -n ${FAKE_UNITY_NOMARK:-} ]] || printf 'FFXU %s\n' "$marker" >> "$log"
        fi
        if [[ $method == BuildLinux64 ]]; then
            player=$FFXU_PLAYER_DIR/linux64
            mkdir -p "$player"; echo player > "$player/FFXUnity.x86_64"; chmod +x "$player/FFXUnity.x86_64"
            if [[ -z ${FAKE_UNITY_HALF_PLAYER:-} ]]; then
                mkdir -p "$player/FFXUnity_Data/Managed"; echo managed > "$player/FFXUnity_Data/Managed/asm.dll"
            fi
        fi
        ;;
    test)
        if [[ -z ${FAKE_UNITY_NOXML:-} && -n $out ]]; then
            if [[ -n ${FAKE_UNITY_FAILTESTS:-} ]]; then
                printf '%s\n' '<test-run id="2" result="Failed" total="3" passed="2" failed="1">' '</test-run>' > "$out"
                exit 3
            fi
            printf '%s\n' '<test-run id="2" result="Passed" total="3" passed="3" failed="0">' '</test-run>' > "$out"
        fi
        ;;
esac
exit "${FAKE_UNITY_EXIT:-0}"
EOF
chmod +x "$bin/ssh" "$bin/rsync" "$bin/unity"
# What a caller of tools/unity.sh loads: the script under test, then stand-ins for this machine's slots and editor.
cat > "$tmp/stubs.sh" <<'EOF'
take_build_lock() { printf 'build-lock %s\n' "$*" >> "$SIM_CALLS"; }
take_unity_lock() { printf 'unity-lock\n' >> "$SIM_CALLS"; }
take_light_lock() { :; }
drop_light_lock() { :; }
editor() { printf 'local-editor'; printf ' %s' "$@"; printf '\n'; }
quick_check() { printf 'quick-check\n'; }
try_scripts_only_build() { printf 'scripts-only\n'; }
write_player_build_state() { printf 'player-state %s\n' "$1" >> "$SIM_CALLS"; }
EOF
printf '. "%s/unity.sh"\n. "%s/stubs.sh"\n' "$ut" "$tmp" > "$tmp/env.sh"
# The checkout: a small project with a file of every kind the sync treats differently. The plug-in is not in git.
echo 'class A {}' > "$p/Assets/a.cs"
echo png > "$p/Assets/Sub/b.png"
echo so > "$p/Assets/FFXU/Plugins/Linux/x86_64/libffx_unity_core.so"
echo '{}' > "$p/Packages/manifest.json"
echo '6000.3.29f1' > "$p/ProjectSettings/ProjectVersion.txt"
echo 'PlayerSettings' > "$p/ProjectSettings/ProjectSettings.asset"
for f in Library/Cache Temp/t Logs/l UserSettings/u obj/o x.csproj sub/y.csproj z.sln z.slnx; do echo x > "$p/$f"; done
git -C "$co" init -q
git -C "$co" add unity/FFXUnity/Assets/a.cs unity/FFXUnity/Assets/Sub/b.png unity/FFXUnity/Packages unity/FFXUnity/ProjectSettings
git -C "$co" -c user.name=t -c user.email=t@example commit -qm init
# The host: a run folder with a warm Library and a stale file, and things outside it that must never be touched.
other=$base/ffxu-runs/other
mkdir -p "$rdir/project/Assets" "$rdir/project/Library" "$rdir/player" "$rdir/scratch" "$rdir/other" "$base/elsewhere" \
    "$other/project" "$other/scratch"
echo warm > "$rdir/project/Library/warm.txt"
echo stale > "$rdir/project/Assets/stale.cs"
echo keep > "$rdir/other/keep.txt"; echo keep > "$rdir/player/keep.txt"; echo keep > "$base/elsewhere/keep.txt"
export FFXU_UNITY_HOST=test-box FFXU_XLEFT_BASE="$base" FFXU_UNITY_LIB_ONLY=1
REAL_FLOCK=$(command -v flock)   # the stubs that stand in for a host's flock hand the rest to the real one

fail() { printf 'FAIL: %s\n' "$*" >&2; exit 1; }
ok() { printf 'remote %s: ok\n' "$*"; }
# A caller (the code sources env.sh) runs in a session of its own: nothing it starts may outlive it.
start() {   # $1 = output file, $2 = code, $3 = `local` = with FFXU_UNITY_HOST unset
    local unset_host=()
    [[ ${3:-} == local ]] && unset_host=(-u FFXU_UNITY_HOST)
    CALLER_CODE=$2 setsid env "${unset_host[@]}" \
        bash -c '. "$0"; eval "$CALLER_CODE"' "$tmp/env.sh" > "$1" 2>&1 &
    started+=($!); caller_pid=$!
}
session_empty() { [[ -z $(ps -o pid= -s "$1" 2>/dev/null || true) ]]; }
finish() {   # $1 = a caller's PID: waits for it; rc is its exit status; its session must be empty
    rc=0
    wait "$1" || rc=$?
    wait_for 5 session_empty "$1" || true   # rsync's helpers take a moment to go
    session_empty "$1" || fail "processes left in a caller's session: $(left "$1")"
}
run_caller() { start "$1" "$2" "${3:-}"; finish "$caller_pid"; }
wait_for() {   # $1 = seconds, the rest = a check; the test fails when it never holds
    local end=$((SECONDS + $1))
    until "${@:2}"; do (( SECONDS < end )) || fail "timed out after $1 s: ${*:2}"; sleep 0.05; done
}
lock_free() ( exec 9>"$lock"; flock --shared --nonblock 9 )
lock_held() { ! lock_free; }
editors() { grep -c '^start' "$SIM_TIMES" || true; }
editors_at_least() { (( $(editors) >= $1 )); }
left() { printf '%s\n' $(ps -o args= -s "$1" 2>/dev/null | tr '\n' ';'); }
# No two editors ran at the same time (their start and end times, by PID).
serialized() {
    awk '/^start/ { st[$2]=$3 } /^end/ { en[$2]=$3 }
        END { for (a in en) for (b in en) if (a < b && st[a] < en[b] && st[b] < en[a]) {
                  print "editors " a " and " b " ran at the same time"; exit 1 } }' "$SIM_TIMES"
}
# In a remote_ssh call, the command string may expand remote_quote calls and nothing else: a bare $var there would
# be read again by the host's login shell.
remote_lines_ok() {
    local line body rest c depth n=0
    while IFS= read -r line; do
        [[ $line == *'remote_ssh "$'*'" "'* ]] || continue
        n=$((n + 1)); rest=""
        body=${line#*remote_ssh \"\$*\" \"}
        while [[ $body == *'$(remote_quote '* ]]; do
            rest+=${body%%"$"*}   # the text before the group (the only $ there starts the group)
            body=${body#*"\$(remote_quote "}; depth=1
            while (( depth > 0 )); do c=${body:0:1}; body=${body:1}; [[ $c == '(' ]] && depth=$((depth + 1)); [[ $c == ')' ]] && depth=$((depth - 1)); done
        done
        rest+=${body%%\"*}
        [[ $rest != *'$'* ]] || { echo "remote_ssh expands more than remote_quote: $line" >&2; return 1; }
    done < "$ut/unity.sh"
    (( n > 0 ))
}

# --- 1. Quoting: every argument comes back whole through a fresh parse (bash's eval, and the stub's shell) --------------
. "$ut/unity.sh"
set -euo pipefail
args=( '' ' ' 'a b' '|' 'QuitCodes|UiOrderTests' '$HOME' '${x}' '`id`' '*' '*.cs' '?' '[a-z]' '~' '=ls' '/=x' 'a=b' "it's"
    '"' '\' 'a\b' '#' ';' '&&' '>' '<' '(' ')' '{a,b}' $'a\nb' $'a\tb' '!' '!r' '^' '%' '-' '--' '%s' '%q' 'x;y' 'a  b' '  lead'
    'trail  ' '$(echo hi)' '${(z)x}' '${=x}' '${~x}' '~root' '=cmd' '*(.)' '<(ls)' '«ünï»' "a'b\"c" '$$' '$!' '$@' '$*' )
quoted=$(remote_quote "${args[@]}")
quoted=${quoted% }   # remote_quote ends each argument with the space before the next one
form="^('[^']*'|\\\\')+( ('[^']*'|\\\\')+)*$"
[[ $quoted =~ $form ]] || fail "not single-quoted tokens: $quoted"
eval "got=($quoted)"
[[ ${#got[@]} == ${#args[@]} ]] || fail "round trip: ${#args[@]} arguments left, ${#got[@]} came back"
for i in "${!args[@]}"; do [[ ${got[i]} == "${args[i]}" ]] || fail "argument $i came back as: ${got[i]}"; done
remote_ssh test-box "printf '%s\\0' $(remote_quote "${args[@]}")" </dev/null > "$tmp/round" || fail 'the ssh round trip failed'
mapfile -d '' -t got < "$tmp/round"
[[ ${#got[@]} == ${#args[@]} ]] || fail "ssh round trip: ${#args[@]} arguments left, ${#got[@]} came back"
for i in "${!args[@]}"; do [[ ${got[i]} == "${args[i]}" ]] || fail "over ssh, argument $i came back as: ${got[i]}"; done
# The lane's first fix (printf %q) breaks on test-box's zsh: a leading `=` stays bare and zsh turns `=ls` into a path.
[[ $quoted == *" '=ls' "* ]] || fail "'=ls' is not single-quoted"
ok "quoting: ${#args[@]} hostile arguments intact through $sim_shell"

# --- 2. The script: every remote command line is built from remote_quote alone ---------------------------------------
! grep -qF "printf '%q '" "$ut/unity.sh" || fail 'printf %q is back (not safe on zsh)'
remote_lines_ok || fail 'a remote_ssh command line expands more than remote_quote calls'
[[ $(grep -cE '^[[:space:]]*(command |exec )?ssh ' "$ut/unity.sh") == 1 ]] || fail 'ssh is called outside remote_ssh'
! grep -nE '"\$\{?(host|remote_host)\}?:' "$ut/unity.sh" | grep -v remote_rsync | grep . || fail 'a host path is given to rsync outside remote_rsync'
ok 'source: remote lines are remote_quote only; ssh and rsync go through the one door'

# --- 3. The sync: the host copy is the mirror's file set; nothing outside the run folder is touched ---------------------
: > "$SIM_CALLS"
run_caller "$tmp/sync.out" 'remote_sync test-box "$(remote_dir)"'
(( rc == 0 )) || fail "remote_sync returned $rc: $(cat "$tmp/sync.out")"
grep -qF "ssh test-box mkdir -p -- '$rdir/project' '$rdir/player' '$rdir/scratch'" "$SIM_CALLS" || fail 'the mkdir line is not quoted'
(sync_mirror) >/dev/null 2>&1 || fail 'sync_mirror failed on the fake project'
mirror=$co/.scratch/unity-mirror/FFXUnity
(cd "$mirror" && find . -type f | sort) > "$tmp/mirror.list"
(cd "$rdir/project" && find . -type f | sort) > "$tmp/host.list"
printf '%s\n' $(cd "$rdir/project" && find . -type f ! -path './Library/*' | sort) > "$tmp/host2.list"
diff "$tmp/mirror.list" "$tmp/host2.list" || fail 'the host copy differs from the mirror'
sort > "$tmp/expected.list" <<'EOF'
./Assets/a.cs
./Assets/FFXU/Plugins/Linux/x86_64/libffx_unity_core.so
./Assets/Sub/b.png
./Packages/manifest.json
./ProjectSettings/ProjectSettings.asset
./ProjectSettings/ProjectVersion.txt
./Library/warm.txt
EOF
diff "$tmp/host.list" "$tmp/expected.list" || fail 'the host copy is not the expected file set'
[[ $(cat "$rdir/project/Library/warm.txt") == warm ]] || fail 'the warm Library did not stay'
for f in "$rdir/other/keep.txt" "$rdir/player/keep.txt" "$base/elsewhere/keep.txt"; do
    [[ $(cat "$f") == keep ]] || fail "touched outside the run folder: $f"
done
! grep '^rsync -e ' "$SIM_RSYNC" | grep -v 'BatchMode=yes' | grep . || fail 'rsync to the host without BatchMode'
ok 'sync: host copy = mirror set, Library kept, stale file gone, outside untouched, BatchMode'

# --- 4. The host's lock: one editor on the host, whatever checkout asks -----------------------------------------
a=$(FFXU_XLEFT_DIR=$base/ffxu-runs/one remote_lock_file); b=$(FFXU_XLEFT_DIR=$base/ffxu-runs/two remote_lock_file)
[[ $a == "$base/ffxu-runs/.unity-host.lock" && $b == "$a" ]] || fail 'the lock is not one file for the whole host'
: > "$SIM_TIMES"
start "$tmp/l1.out" 'remote_run_method CompileAll "$scratch/unity-l1.log" "compile ok"'; p1=$caller_pid
wait_for 10 editors_at_least 1
start "$tmp/l2.out" 'export FFXU_XLEFT_DIR="$FFXU_XLEFT_BASE/ffxu-runs/other"; remote_run_method CompileAll "$scratch/unity-l2.log" "compile ok"'
p2=$caller_pid
finish "$p1"; (( rc == 0 )) || fail "the first run returned $rc: $(cat "$tmp/l1.out")"
finish "$p2"; (( rc == 0 )) || fail "the second run returned $rc: $(cat "$tmp/l2.out")"
grep -qF 'Waiting for the other Unity job on test-box (held by: testbox-builds: CompileAll (PID' "$tmp/l2.out" || fail 'the second run did not wait'
serialized || fail 'two editors ran at once on the host'
(( $(editors) == 2 )) || fail 'expected two editors'
grep -q 'testbox-builds: CompileAll (PID ' "$lock.holder" || fail 'the holder file does not name the last editor'
ok 'lock: one file per host; two checkouts serialised, the waiter told who holds it'
# A caller killed while its editor runs: the editor is left to finish (nobody on the host is told), the lock frees then.
: > "$SIM_TIMES"
start "$tmp/k1.out" 'export FAKE_UNITY_SLEEP=3; remote_run_method CompileAll "$scratch/unity-k1.log" "compile ok"'; p1=$caller_pid
wait_for 10 editors_at_least 1
kill -KILL "$p1"; wait "$p1" 2>/dev/null || true
sleep 1
lock_free && fail "the lock was freed while the editor on the host still runs: $(tr '\n' ';' < "$SIM_TIMES") holder=$(cat "$lock.holder" 2>/dev/null)"
wait_for 20 lock_free
[[ $(grep -c '^end' "$SIM_TIMES") == 1 ]] || fail 'the editor did not finish by itself'
wait_for 5 session_empty "$p1"
ok 'lock: a caller killed under way leaves its editor to finish, and the lock frees then'
# A caller killed while it waits for the lock: nothing is left on the host, and no editor starts after it.
: > "$SIM_TIMES"
( exec 9>"$lock"; flock --exclusive 9; echo 'some-lane: BuildLinux64 (PID 1, since 10:00)' > "$lock.holder"; sleep 300 ) &
holder_pid=$!
wait_for 10 lock_held
start "$tmp/k2.out" 'remote_run_method CompileAll "$scratch/unity-k2.log" "compile ok"'; p1=$caller_pid
wait_for 15 grep -qF 'Waiting for the other Unity job on test-box (held by: some-lane: BuildLinux64' "$tmp/k2.out"
kill -KILL "$p1"; wait "$p1" 2>/dev/null || true
kill "$holder_pid"; wait "$holder_pid" 2>/dev/null || true; holder_pid=""
wait_for 10 lock_free
sleep 1
(( $(editors) == 0 )) || fail 'an editor nobody waits for was started'
wait_for 5 session_empty "$p1"
ok 'lock: a caller killed while it waits leaves nothing on the host and starts no editor'
# A host where the lock cannot be looked at (no flock there): said once, the run ends, no editor, never "waiting".
mkdir -p "$tmp/noflock" "$tmp/loserace"
printf '#!/bin/bash\nexit 127\n' > "$tmp/noflock/flock"
printf '#!/bin/bash\nfor a in "$@"; do [[ $a == --exclusive ]] && exit 1; done\nexec "$REAL_FLOCK" "$@"\n' > "$tmp/loserace/flock"
chmod +x "$tmp/noflock/flock" "$tmp/loserace/flock"
export SIM_NOFLOCK="$tmp/noflock" SIM_LOSERACE="$tmp/loserace" REAL_FLOCK
: > "$SIM_TIMES"; : > "$SIM_CALLS"
start "$tmp/nf.out" 'export PATH="$SIM_NOFLOCK:$PATH"; remote_run_method CompileAll "$scratch/unity-nf.log" "compile ok"'
p1=$caller_pid
wait_for 10 grep -qF 'Could not look at the editor lock' "$tmp/nf.out"
finish "$p1"; (( rc == 127 )) || fail "a host without flock returned $rc: $(cat "$tmp/nf.out")"
! grep -q 'Waiting for the other Unity job' "$tmp/nf.out" || fail 'a host without flock is reported as busy'
(( $(grep -c 'flock --shared' "$SIM_CALLS") == 1 )) || fail 'the lock was probed again on a host that cannot be probed'
(( $(editors) == 0 )) || fail 'an editor was started on a host whose lock cannot be looked at'
ok 'lock: a host without flock ends the run at once with a message (one probe, no editor)'
# A run that keeps losing the race for the lock (another job takes it between the look and the try) gives up.
: > "$SIM_TIMES"; : > "$SIM_CALLS"
start "$tmp/lr.out" 'export PATH="$SIM_LOSERACE:$PATH"; remote_run_method CompileAll "$scratch/unity-lr.log" "compile ok"'
finish "$caller_pid"; (( rc == 1 )) || fail "a run that keeps losing the lock race returned $rc: $(cat "$tmp/lr.out")"
grep -qF 'Kept losing the race for the editor lock on test-box (5 times)' "$tmp/lr.out" || fail 'nothing said about losing the race'
n=$(grep -c 'unity-on-host' "$SIM_CALLS"); (( n == 5 )) || fail "the editor was tried $n times (5 expected)"
(( $(editors) == 0 )) || fail 'an editor ran although its script never got the lock'
ok 'lock: a run that keeps losing the race for the lock gives up after 5 tries'
# --- 5. Verdicts: the exit status and the fetched log tell a failed remote run from a good one -------------------------
rm -f "$scratch"/unity-v*.log
run_caller "$tmp/v1.out" 'remote_run_method CompileAll "$scratch/unity-v1.log" "compile ok"'
(( rc == 0 )) || fail "a good remote run returned $rc: $(cat "$tmp/v1.out")"
grep -q '^FFXU compile ok' "$co/.scratch/unity-v1.log" || fail 'the log of a good run was not fetched'
run_caller "$tmp/v2.out" 'FAKE_UNITY_CS=1 FAKE_UNITY_EXIT=1 remote_run_method CompileAll "$scratch/unity-v2.log" "compile ok"'
(( rc == 1 )) || fail "a compile error came home as $rc"
grep -q 'error CS0103' "$co/.scratch/unity-v2.log" || fail 'the log of a failed run was not fetched'
run_caller "$tmp/v3.out" 'FAKE_UNITY_EXIT=3 remote_run_method CompileAll "$scratch/unity-v3.log" "compile ok"'
(( rc == 3 )) || fail "the editor's exit 3 came home as $rc"
[[ -s $co/.scratch/unity-v3.log ]] || fail 'no log came home after exit 3'
run_caller "$tmp/v4.out" 'FAKE_UNITY_NOMARK=1 remote_run_method CompileAll "$scratch/unity-v4.log" "compile ok"'
(( rc == 1 )) && grep -q 'Remote Unity exited without reporting completion' "$tmp/v4.out" || fail 'a run without its completion line was not reported'
run_caller "$tmp/v5.out" 'remote_host=nowhere remote_run_method CompileAll "$scratch/unity-v5.log" "compile ok"'
(( rc == 255 )) && grep -q 'ssh to the editor host nowhere failed' "$tmp/v5.out" || fail "an unreachable host came home as $rc"
ok 'verdicts: 0; 1 with the log (compile error); 3 kept; 1 (no completion line); 255 (host away)'

# --- 6. `test` on the host: the filter arrives as one argument, the XML is judged here, no watchdog is left -----------
printf '%s\n' 'A|B "q" '"'"'q'"'"' $HOME `id` =ls * ? ~ ; echo SEMI && echo AMP \ # tail' '	x	y ${(z)x} [ (' > "$tmp/filter"
nasty=$(cat "$tmp/filter")
export FFXU_TEST_FILTER_FILE="$tmp/filter"
mapfile -d '' argv < "$SIM_ARGV"
run_caller "$tmp/t1.out" 'main test EditMode "$(cat "$FFXU_TEST_FILTER_FILE")"'
(( rc == 0 )) || fail "a passing remote test returned $rc: $(cat "$tmp/t1.out")"
mapfile -d '' argv < "$SIM_ARGV"
results=$(sed -n 's/^EditMode results: //p' "$tmp/t1.out")
[[ -n $results ]] || fail 'no results path printed'
expect=(test "$rdir/project" --mode EditMode --filter "$nasty" --output "$rdir/scratch/$(basename -- "$results")" -- -nographics -job-worker-count 2)
[[ ${argv[*]+x} && ${#argv[@]} == ${#expect[@]} ]] || fail "the editor on the host got ${#argv[@]} arguments, expected ${#expect[@]}"
for i in "${!expect[@]}"; do [[ ${argv[$i]} == "${expect[$i]}" ]] || fail "editor argument $i differs: got $(printf %q "${argv[$i]}"), want $(printf %q "${expect[$i]}")"; done
grep -q 'result="Passed"' "$results" || fail 'the passing XML was not fetched'
run_caller "$tmp/t2.out" 'export FAKE_UNITY_FAILTESTS=1; main test EditMode "$(cat "$FFXU_TEST_FILTER_FILE")"'
(( rc == 3 )) || fail "a failing remote test returned $rc"
results=$(sed -n 's/^EditMode results: //p' "$tmp/t2.out")
grep -q 'failed="1"' "$results" || fail 'the failing XML was not fetched'
run_caller "$tmp/t3.out" 'export FAKE_UNITY_NOXML=1; main test EditMode "$(cat "$FFXU_TEST_FILTER_FILE")"'
(( rc == 1 )) && grep -q 'wrote no results XML' "$tmp/t3.out" || fail "a test without XML returned $rc"
ok 'test: filter intact as one argument (quotes, |, $, glob, newline); XML fetched, failed judged; no XML = 1'

# --- 7. Unset FFXU_UNITY_HOST: the old local path. No ssh, no rsync, this machine's slots, the local editor -----------
run_local() {   # as run_caller, but without the session check: the local test path's watchdog is as before B556
    # FFXU_UNITY_MIRROR=0: whether the main tree's editor is open on this machine must not decide what the test sees
    start "$1" "export FFXU_UNITY_MIRROR=0; $2" local; rc=0; wait "$caller_pid" || rc=$?
}
: > "$SIM_CALLS"; : > "$SIM_RSYNC"
run_local "$tmp/lo1.out" 'main check'; (( rc == 0 )) && grep -q '^quick-check$' "$tmp/lo1.out" || fail "local quick check: $rc"
run_local "$tmp/lo2.out" 'export FFXU_UNITY_CHECK_MODE=editor; main check'; grep -q '^local-editor run' "$tmp/lo2.out" || fail 'no local editor for check'
run_local "$tmp/lo3.out" 'main build linux64 --full'; grep -q '^local-editor run' "$tmp/lo3.out" || fail 'no local editor for build linux64'
run_local "$tmp/lo4.out" 'main build win64'; grep -q '^local-editor run' "$tmp/lo4.out" || fail 'no local editor for build win64'
run_local "$tmp/lo5.out" 'main test EditMode QuitCodes'; grep -q '^local-editor test' "$tmp/lo5.out" || fail 'no local editor for test'
run_local "$tmp/lo6.out" 'main csproj'; grep -q '^local-editor run' "$tmp/lo6.out" || fail 'no local editor for csproj'
run_local "$tmp/lo7.out" 'main settings'; grep -q '^local-editor run' "$tmp/lo7.out" || fail 'no local editor for settings'
run_local "$tmp/lo8.out" 'main configure-splash'; grep -q '^local-editor run' "$tmp/lo8.out" || fail 'no local editor for configure-splash'
run_local "$tmp/lo9.out" 'main open'; grep -q '^local-editor open' "$tmp/lo9.out" || fail 'no local editor for open'
! grep -q '^ssh ' "$SIM_CALLS" && [[ ! -s $SIM_RSYNC ]] || fail "the local path used ssh or rsync: $(head -c 500 "$SIM_CALLS") RS: $(head -c 500 "$SIM_RSYNC")"
(( $(grep -c "^build-lock" "$SIM_CALLS") == 8 && $(grep -c "^unity-lock" "$SIM_CALLS") == 8 )) || fail "the local path slots: $(grep -c "^build-lock" "$SIM_CALLS") build, $(grep -c "^unity-lock" "$SIM_CALLS") unity (expected 8 each)"
grep -q '^local-editor run .*--log-file' "$tmp/lo3.out" || fail 'the local editor line lost its shape'
! grep -q 'remote' "$tmp/lo1.out" "$tmp/lo3.out" "$tmp/lo5.out" || fail 'the local path printed remote lines'
ok 'local path without FFXU_UNITY_HOST: no ssh, no rsync; check, build, test, csproj, settings, splash, open as before'

# --- 8. Refusals: exit 2 with a clear line, before any lock, ssh or rsync -----------------------------------------
export FFXU_UNITY_HOST=test-box FFXU_XLEFT_BASE="$base"
: > "$SIM_CALLS"; : > "$SIM_RSYNC"
refused() {   # $1 = output file, $2 = code, $3 = text the message must have
    run_caller "$1" "$2"
    (( rc == 2 )) && grep -qF -- "$3" "$1" || fail "not refused with exit 2 ($3): rc=$rc $(head -c 300 "$1")"
}
refused "$tmp/r1.out" 'FFXU_BACKEND=il2cpp main build linux64' 'is not supported in lane B556'
refused "$tmp/r2.out" 'main build win64' 'build win64 on a remote editor host (test-box)'
refused "$tmp/r3.out" 'main open' 'open is a local interactive editor'
refused "$tmp/r4.out" 'main configure-splash' 'configure-splash edits settings'
# One caller each (a refusal ends its caller), also with `set -e` off for main: `main check || rc=$?` must not
# let the run go on to the locks.
# The value travels in the environment (no quoting layers); the caller runs main with `set -e` off for it.
refused_dirs=0
for v in / /a a/b '/a b' "/a'b" /a/../b /a/./b '/a/*' relative/x/y "$base/ffxu-runs/x y"; do
    FFXU_TEST_BAD="$v" refused "$tmp/r5.out" 'FFXU_XLEFT_DIR="$FFXU_TEST_BAD" main check || rc=$?; exit "$rc"' 'Remote run folders must be absolute paths'
    refused_dirs=$((refused_dirs + 1))
done
for v in / '//a b' relative; do
    FFXU_TEST_BAD="$v" refused "$tmp/r6.out" 'FFXU_XLEFT_BASE="$FFXU_TEST_BAD" main check || rc=$?; exit "$rc"' 'Remote run folders must be absolute paths'
    refused_dirs=$((refused_dirs + 1))
done
(( refused_dirs == 13 )) || fail 'folder list changed'
[[ ! -s $SIM_CALLS && ! -s $SIM_RSYNC ]] || fail 'a refusal took a lock, used ssh or rsync'
ok 'refusals (il2cpp, win64, open, configure-splash, 13 odd remote folders): exit 2, a clear line, nothing taken'

# --- 9. The player fetch: complete or nothing. A failed or half fetch leaves the old player and no leftovers ------------
export FFXU_PLAYER_DIR=$co/.build/player
mkdir -p "$FFXU_PLAYER_DIR/linux64/FFXUnity_Data/Managed"
echo old > "$FFXU_PLAYER_DIR/linux64/FFXUnity.x86_64"; echo m > "$FFXU_PLAYER_DIR/linux64/FFXUnity_Data/Managed/asm.dll"
old_intact() { [[ $(cat "$FFXU_PLAYER_DIR/linux64/FFXUnity.x86_64") == old && -f $FFXU_PLAYER_DIR/linux64/FFXUnity_Data/Managed/asm.dll ]]; }
no_leftovers() { [[ -z $(ls -d "$FFXU_PLAYER_DIR"/linux64.fetch.* "$FFXU_PLAYER_DIR"/linux64.old.* 2>/dev/null) ]]; }
rm -rf -- "$rdir/player/linux64"; mkdir -p "$FFXU_PLAYER_DIR/linux64.fetch.stale"
rc=0; remote_fetch_player test-box "$rdir" >/dev/null 2>&1 || rc=$?   # nothing on the host: rsync fails
(( rc == 1 )) && old_intact && no_leftovers || fail "a failed fetch: rc=$rc, old intact or leftovers wrong"
mkdir -p "$rdir/player/linux64"; echo half > "$rdir/player/linux64/FFXUnity.x86_64"; chmod +x "$rdir/player/linux64/FFXUnity.x86_64"
rc=0; fetch_out=$(remote_fetch_player test-box "$rdir" 2>&1) || rc=$?
(( rc == 1 )) && old_intact && no_leftovers && grep -q 'No complete player came back' <<< "$fetch_out" || fail "a half player: rc=$rc $fetch_out"
mkdir -p "$rdir/player/linux64/FFXUnity_Data/Managed"; echo dll > "$rdir/player/linux64/FFXUnity_Data/Managed/asm.dll"
rc=0; remote_fetch_player test-box "$rdir" >/dev/null 2>&1 || rc=$?
(( rc == 0 )) && [[ $(cat "$FFXU_PLAYER_DIR/linux64/FFXUnity.x86_64") == half ]] && no_leftovers || fail "a good fetch: rc=$rc"
ok 'player fetch: failed and half fetches leave the old player, no fetch or .old leftovers; a good one replaces it'

# --- 9b. `build linux64` on the host: no half player is marked good --------------------------------------------------
: > "$SIM_CALLS"
echo old > "$FFXU_PLAYER_DIR/linux64/FFXUnity.x86_64"; echo m > "$FFXU_PLAYER_DIR/linux64/FFXUnity_Data/Managed/asm.dll"
rm -rf -- "$rdir/player/linux64"
run_caller "$tmp/b1.out" 'export FAKE_UNITY_HALF_PLAYER=1; main build linux64'
(( rc == 1 )) && grep -q 'No complete player came back' "$tmp/b1.out" && old_intact && no_leftovers || fail "a half remote build returned $rc"
! grep -q '^player-state' "$SIM_CALLS" || fail 'a half player was stamped as built'
run_caller "$tmp/b2.out" 'main build linux64'
(( rc == 0 )) && grep -q "Player fetched from test-box:$rdir/player/linux64" "$tmp/b2.out" || fail "a good remote build returned $rc: $(tail -c 300 "$tmp/b2.out")"
grep -q 'scripts-only reuse is local-only; building in full on the host' "$tmp/b2.out" || fail 'the forced full build was not said'
(( $(grep -c '^player-state' "$SIM_CALLS") == 1 )) || fail 'the player build state was not written once'
mapfile -d '' argv < "$SIM_ARGV"
[[ ${argv[*]} == *"run $rdir/project --log-file $rdir/scratch/unity-BuildLinux64.log"*'-executeMethod FFXU.Editor.BuildChecks.BuildLinux64' ]] \
    || fail "the build's editor line: ${argv[*]}"
ok 'build linux64: half player = exit 1, old player kept, nothing stamped; good = player home, state written once'

# --- 11. FFXU_UNITY_SOURCE=head: committed files and the working-tree plug-in go; the export is removed even on failure
echo 'class U {}' > "$p/Assets/u.cs"
run_caller "$tmp/h1.out" 'export FFXU_UNITY_SOURCE=head FAKE_UNITY_EXIT=1; main check'
(( rc == 1 )) || fail "a failing HEAD run returned $rc: $(tail -c 300 "$tmp/h1.out")"
export_left() { ls -d "$co"/.scratch/unity-head.* 2>/dev/null | grep . || [[ -e $co/.scratch/.remote-head-dir ]]; }
export_left && fail 'a failed run left its HEAD export behind'
[[ $(cat "$rdir/project/Assets/a.cs") == 'class A {}' && ! -e $rdir/project/Assets/u.cs && -f $rdir/project/Assets/FFXU/Plugins/Linux/x86_64/libffx_unity_core.so ]] \
    || fail 'the HEAD export is not HEAD plus the working-tree plug-in'
run_caller "$tmp/h2.out" 'export FFXU_UNITY_SOURCE=head; main check'
(( rc == 0 )) && ! export_left || fail "a good HEAD run: rc=$rc, export left: $(export_left)"
ok 'HEAD source: committed files + working-tree plug-in on the host; the export is gone after a failed and a good run'

# --- Whole run: --delete only ever reached the run folder on the host or this checkout --------------------------------
stray=$(awk -v r="$rdir/" -v c="$co/" '/--delete/ { if (index($NF, r) != 1 && index($NF, c) != 1) print }' "$SIM_RSYNC")
[[ -z $stray ]] || fail "rsync --delete outside the run folder: $stray"
(( $(grep -c -- '--delete' "$SIM_RSYNC") > 0 )) || fail 'the sync never used --delete (the stale-file check above proved nothing)'
echo "unity remote test: PASS (quoting, sync parity, host lock, verdicts, test, local path, refusals, player fetch, HEAD export; $sim_shell as the login shell)"
