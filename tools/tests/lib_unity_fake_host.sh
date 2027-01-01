#!/usr/bin/env bash
# The simulated editor host for tools/unity.sh's remote tests (lanes B556, B566). Source it (after `set -euo pipefail`)
# from tools/tests/test_unity_remote.sh, test_unity_remote_guards.sh and test_unity_exit_status.sh: it builds a
# temporary checkout with the tools under test copied into it and ssh, rsync, unity and Xvfb replaced on PATH, sets the
# traps that clean it up, and defines the helpers the tests call. No network, no box, no editor, and no real machine
# lock: the checkout is its own git repository, so the slot files tools/shared.sh uses are its own too.
# The ssh stub does what the real one does at the heart of it (joins the arguments with spaces and hands the line to
# a fresh shell), the rsync stub maps x-left:/path onto a local folder, the fake unity writes the log, results and
# player a real one would, the fake Xvfb honours -displayfd. The lock is a real flock. The simulated login shell is
# zsh where it is installed (x-left's shell), else bash.
# SIM_UNITY_SH is the copy of tools/unity.sh under test, for a test that runs it as a script of its own.
# Before sourcing: FAKE_HOST_CHECKOUT (default xleft-builds) names the simulated checkout, and with it the run folder
# it has on the host. FAKE_HOST_REAL_LOCKS=1 keeps tools/shared.sh's real take_build_lock, take_unity_lock and the
# drop_* functions (their history goes to $FAKE_HOST_LOCK_LOG) instead of stand-ins that only note the call.

export LC_ALL=C
repo=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)
real_rsync=$(command -v rsync)
sim_shell=$(command -v zsh || command -v bash)
tmp=$(mktemp -d)
co=$tmp/co/${FAKE_HOST_CHECKOUT:-xleft-builds}   # the simulated checkout; the tools under test are copied into it, so
ut=$co/tools                        # every path the script derives (project, scratch, the shared tree) stays inside $tmp
hostroot=$tmp/host                  # the simulated host's file system
base=$hostroot/data/shared          # FFXU_XLEFT_BASE there
rdir=$base/ffxu-runs/$(basename -- "$co")   # its run folder for this checkout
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
# The script under test is the worktree's; FAKE_HOST_UNITY_SH names another copy (an older revision, to show what a
# test catches there).
cp "$repo/tools/shared.sh" "$repo/tools/mem-guard.sh" "$repo/tools/test-buckets.py" "$repo/tools/check-test-filter.py" "$ut/"
export FFXU_MIN_AVAIL_MB=0   # the simulated editor needs no memory: never wait for this machine's
cp "${FAKE_HOST_UNITY_SH:-$repo/tools/unity.sh}" "$ut/unity.sh"
export PATH="$bin:$PATH" REAL_RSYNC=$real_rsync SIM_HOSTROOT=$hostroot SIM_SHELL=$sim_shell SIM_UNITY_SH=$ut/unity.sh
export SIM_CALLS=$tmp/calls SIM_RSYNC=$tmp/rsync-calls SIM_ARGV=$tmp/argv SIM_TIMES=$tmp/times FAKE_UNITY_SLEEP=0.4
export SIM_XVFB=$tmp/xvfb SIM_DISPLAY=$tmp/display SIM_TREE=$tmp/tree
export FFXU_BUILD_LOCK_LOG=$tmp/build-lock.log FAKE_HOST_LOCK_LOG=$tmp/build-lock.log
: > "$SIM_CALLS"; : > "$SIM_RSYNC"; : > "$SIM_TIMES"; : > "$SIM_XVFB"; : > "$SIM_DISPLAY"; : > "$SIM_TREE"

# --- the simulated host ------------------------------------------------------------------------------------------
cat > "$bin/ssh" <<'EOF'
#!/usr/bin/env bash
# ssh joins its command arguments with spaces, and the host's login shell parses that line again: the same here,
# on this machine. Any host but x-left is unreachable.
set -euo pipefail
while [[ $# -gt 0 && $1 != x-left && $1 != nowhere ]]; do shift; done
[[ $# -gt 0 ]] || { echo 'ssh stub: no host' >&2; exit 99; }
printf 'ssh %s\n' "$*" >> "$SIM_CALLS"
[[ $1 == x-left ]] || { echo "ssh: Could not resolve hostname $1: Name or service not known" >&2; exit 255; }
shift
exec "$SIM_SHELL" -c "$*"
EOF
cat > "$bin/rsync" <<'EOF'
#!/usr/bin/env bash
# rsync to the simulated host: x-left:/path is a local folder. The -e option is recorded (it must never be able to
# prompt), and so is every mapped command line.
set -euo pipefail
args=()
while [[ $# -gt 0 ]]; do
    case $1 in
        -e) printf 'rsync -e %s\n' "$2" >> "$SIM_RSYNC"; shift 2 ;;
        x-left:*) path=${1#x-left:}; [[ $path == "$SIM_HOSTROOT"/* ]] || path="$SIM_HOSTROOT$path"; args+=("$path"); shift ;;
        *:*) echo "rsync: connection unexpectedly closed" >&2; exit 255 ;;
        *) args+=("$1"); shift ;;
    esac
done
printf 'rsync %s\n' "${args[*]}" >> "$SIM_RSYNC"
exec "$REAL_RSYNC" "${args[@]}"
EOF
cat > "$bin/Xvfb" <<'EOF'
#!/usr/bin/env bash
# The simulated X server (lane B566): -displayfd is honoured as the real one's (the display number is written to that
# descriptor once it is up), then it runs until it is ended. Its PID is recorded, so a test can see it start and stop.
set -euo pipefail
fd="" args="$*"
while [[ $# -gt 0 ]]; do
    if [[ $1 == -displayfd ]]; then fd=$2; fi
    shift
done
[[ -n $fd ]] || { echo 'Xvfb stub: no -displayfd' >&2; exit 2; }
if [[ -n ${FAKE_XVFB_FAIL:-} ]]; then echo 'Xvfb stub: failed as asked' >&2; exit 1; fi
echo "start $$ $args" >> "$SIM_XVFB"
printf '77\n' >&"$fd"
exec sleep 600
EOF
cat > "$bin/unity" <<'EOF'
#!/usr/bin/env bash
# The simulated editor CLI. It records its arguments and when it ran, then does what FAKE_UNITY_* says; by default it
# succeeds the way the real one would.
#   Lane B566: CRASH (Unity's crash words on its output and its log, exit 139), EMPTYXML and HALFXML with exit 0
#   (a results XML nobody can judge), TREE (a helper below the CLI and one in a session of its own), HANG (never
#   ends by itself), IGNORE_TERM (with HANG: TERM changes nothing). The display it was given is recorded.
set -euo pipefail
printf '%s\0' "$@" > "$SIM_ARGV"
echo "start $$ $(date +%s.%N) sleep=${FAKE_UNITY_SLEEP:-0}" >> "$SIM_TIMES"
trap 'echo "end $$ $(date +%s.%N)" >> "$SIM_TIMES"' EXIT
echo "display ${DISPLAY:-unset}" >> "$SIM_DISPLAY"
echo "cli $$" >> "$SIM_TREE"   # the editor CLI itself: a test ends a hung one by this PID, never by name
sleep "${FAKE_UNITY_SLEEP:-0}"
log="" out="" method="" prev=""
for a in "$@"; do
    case $prev in --log-file) log=$a ;; --output) out=$a ;; -executeMethod) method=${a#FFXU.Editor.BuildChecks.} ;; esac
    prev=$a
done
crash() {
    printf '%s\n' 'Caught fatal signal - signo:11 code:1 errno:0 addr:0xe8' 'Obtained 50 stack frames.' \
        '#0 0x00007f0000000000 in glib-2.0.so.0' \
        '#1 0x00007f0000000001 in UnityEngine.Screen:GetDisplayLayout (System.Collections.Generic.List`1<UnityEngine.DisplayInfo>)' \
        '#2 0x00007f0000000002 in FFXU.Runtime.UI.OptionsPanel:.ctor ()' \
        '#3 0x00007f0000000003 in FFXU.Runtime.UI.PauseView:.ctor ()'
}
if [[ -n ${FAKE_UNITY_CRASH:-} ]]; then
    if [[ -n $log ]]; then crash > "$log"; fi
    crash
    echo 'Error: Tests failed: Unity process stopped with signal SIGSEGV.'
    exit 139
fi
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
        if [[ -n ${FAKE_UNITY_EMPTYXML:-} && -n $out ]]; then
            : > "$out"
        elif [[ -n ${FAKE_UNITY_HALFXML:-} && -n $out ]]; then
            printf '%s\n' '<test-run id="2" testcasecount="9000" result="InProgress" total="12" passed="12">' > "$out"
        elif [[ -z ${FAKE_UNITY_NOXML:-} && -n $out ]]; then
            if [[ -n ${FAKE_UNITY_FAILTESTS:-} ]]; then
                printf '%s\n' '<test-run id="2" result="Failed" total="3" passed="2" failed="1">' '</test-run>' > "$out"
                exit 3
            fi
            printf '%s\n' '<test-run id="2" result="Passed" total="3" passed="3" failed="0">' '</test-run>' > "$out"
        fi
        ;;
esac
if [[ -n ${FAKE_UNITY_TREE:-} ]]; then
    sleep 600 & echo "broker $!" >> "$SIM_TREE"
    setsid sleep 600 & echo "escaped $!" >> "$SIM_TREE"
fi
if [[ -n ${FAKE_UNITY_HANG:-} ]]; then
    if [[ -n ${FAKE_UNITY_IGNORE_TERM:-} ]]; then trap '' TERM; fi
    sleep 600 & echo "hold $!" >> "$SIM_TREE"
    wait $!
fi
exit "${FAKE_UNITY_EXIT:-0}"
EOF
chmod +x "$bin/ssh" "$bin/rsync" "$bin/unity" "$bin/Xvfb"
# What a caller of tools/unity.sh loads: the script under test, then stand-ins for this machine's slots and editor.
cat > "$tmp/stubs.sh" <<'STUBS'
if [[ ${FAKE_HOST_REAL_LOCKS:-} != 1 ]]; then
    take_build_lock() { printf 'build-lock %s\n' "$*" >> "$SIM_CALLS"; }
    take_unity_lock() { printf 'unity-lock\n' >> "$SIM_CALLS"; }
    take_light_lock() { :; }
    drop_light_lock() { :; }
fi
editor() {
    # The local editor does what the CLI does (it runs it): the same stand-in, so a local build, check or test
    # leaves the log, the player and the results a real one would.
    printf 'local-editor'; printf ' %s' "$@"; printf '\n'
    "$FAKE_HOST_BIN/unity" "$@"
}
quick_check() { printf 'quick-check\n'; }
try_scripts_only_build() { printf 'scripts-only\n'; }
write_player_build_state() { printf 'player-state %s\n' "$1" >> "$SIM_CALLS"; }
STUBS
printf '. "%s/unity.sh"\n. "%s/stubs.sh"\n' "$ut" "$tmp" > "$tmp/env.sh"
# The checkout: a small project with a file of every kind the sync treats differently. The plug-in is not in git.
echo 'class A {}' > "$p/Assets/a.cs"
# What tests read above the project (lane B566): a native source and a doc page, tracked in the checkout.
mkdir -p "$co/native/src" "$co/docs"
echo 'pub fn a() {}' > "$co/native/src/a.rs"; echo '# dev tools' > "$co/docs/dev-tools.md"
echo png > "$p/Assets/Sub/b.png"
echo so > "$p/Assets/FFXU/Plugins/Linux/x86_64/libffx_unity_core.so"
echo '{}' > "$p/Packages/manifest.json"
echo '6000.3.29f1' > "$p/ProjectSettings/ProjectVersion.txt"
echo 'PlayerSettings' > "$p/ProjectSettings/ProjectSettings.asset"
for f in Library/Cache Temp/t Logs/l UserSettings/u obj/o x.csproj sub/y.csproj z.sln z.slnx; do echo x > "$p/$f"; done
git -C "$co" init -q
git -C "$co" add unity/FFXUnity/Assets/a.cs unity/FFXUnity/Assets/Sub/b.png unity/FFXUnity/Packages unity/FFXUnity/ProjectSettings \
    native docs
git -C "$co" -c user.name=t -c user.email=t@example commit -qm init
# The host: a run folder with a warm Library and a stale file, and things outside it that must never be touched.
other=$base/ffxu-runs/other
mkdir -p "$rdir/project/Assets" "$rdir/project/Library" "$rdir/player" "$rdir/scratch" "$rdir/other" "$base/elsewhere" \
    "$other/project" "$other/scratch"
echo warm > "$rdir/project/Library/warm.txt"
echo stale > "$rdir/project/Assets/stale.cs"
echo keep > "$rdir/other/keep.txt"; echo keep > "$rdir/player/keep.txt"; echo keep > "$base/elsewhere/keep.txt"
export FFXU_UNITY_HOST=x-left FFXU_XLEFT_BASE="$base" FFXU_UNITY_LIB_ONLY=1
export REAL_FLOCK=$(command -v flock) FAKE_HOST_BIN=$bin   # the stubs that stand in for a host's flock hand the rest to the real one

fail() { printf 'FAIL: %s\n' "$*" >&2; exit 1; }
ok() { printf 'remote %s: ok\n' "$*"; }
# A caller (the code sources env.sh) runs in a session of its own: nothing it starts may outlive it.
start() {   # $1 = output file, $2 = code, $3 = `local` = with FFXU_UNITY_HOST unset
    local unset_host=()
    [[ ${3:-} == local ]] && unset_host=(-u FFXU_UNITY_HOST)
    # No display server in a caller, as in an ssh session to the host: this machine's own desktop must not be seen
    # there (lane B566 is about an editor that had none).
    CALLER_CODE=$2 setsid env -u DISPLAY -u WAYLAND_DISPLAY "${unset_host[@]}" \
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
# Every process a test made the simulated host start, by the exact PID it recorded (the fake unity's helpers, the fake
# Xvfb): still alive? A test ends whatever is left of its own by these PIDs alone, never by name.
recorded_pids() { awk '{ print $2 }' "$SIM_TREE" "$SIM_XVFB" 2>/dev/null; }
alive() { [[ -n ${1:-} && -d /proc/$1 && $(cut -d' ' -f3 "/proc/$1/stat" 2>/dev/null) != Z ]]; }
end_recorded() {
    local pid
    for pid in $(recorded_pids); do
        if alive "$pid"; then kill -KILL "$pid" 2>/dev/null || true; fi
    done
}
# Hold the host's editor lock like another lane's job would, for as long as the caller waits.
hold_host_lock() {   # $1 = the holder line; sets holder_pid
    ( exec 9>"$lock"; flock --exclusive 9; echo "$1" > "$lock.holder"; sleep 300 ) &
    holder_pid=$!
    wait_for 10 lock_held
}
release_host_lock() {
    [[ -n $holder_pid ]] || return 0
    kill "$holder_pid"; wait "$holder_pid" 2>/dev/null || true; holder_pid=""
    wait_for 10 lock_free
}
