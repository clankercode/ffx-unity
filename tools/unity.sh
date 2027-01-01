#!/usr/bin/env bash
set -euo pipefail
root=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
project="$root/unity/FFXUnity"
scratch="$root/.scratch"
FFXU_LOCK_COMMAND="$0 $*"
# shellcheck source=tools/shared.sh
. "$root/tools/shared.sh"   # $shared: the main tree (the machine-wide Unity lock lives there)
# shellcheck source=tools/mem-guard.sh
. "$root/tools/mem-guard.sh"   # mem_capped: a memory limit for each editor, and a wait for free memory before it
usage() {
    printf 'Usage: %s check|build win64|build linux64|test [EditMode|PlayMode [filter]]|csproj|quickbuild|settings|' "$0" >&2
    printf 'configure-splash|open\n' >&2
    printf '       FFXU_BACKEND=il2cpp %s build linux64   (an IL2CPP player; the project stays Mono)\n' "$0" >&2
    printf '       FFXU_UNITY_HOST=x-left %s build linux64   (editor on that host; docs/dev-tools.md)\n' "$0" >&2
    printf '       FFXU_UNITY_REMOTE_TIMEOUT=5400 FFXU_UNITY_REMOTE_DISPLAY=0: a remote run\'"'"'s time limit (s), private display\n' >&2
    exit 2
}
# The rsync set a mirror sync copies (lane B556 reuses it for the remote editor host): the whole project except
# the caches Unity rewrites and the generated IDE files (the remote editor regenerates those in its Library/).
mirror_excludes=('--exclude' '/Library/' '--exclude' '/Temp/' '--exclude' '/Logs/' '--exclude' '/UserSettings/'
    '--exclude' '/obj/' '--exclude' '*.csproj' '--exclude' '*.sln' '--exclude' '*.slnx')
editor() {
    # the script holds .scratch/unity.lock (fd 9) from before the mirror sync to the end
    local kind=unity-build
    if [[ ${1:-} == test ]]; then
        kind=unity-test
        # The editor asks X11 for its monitors. In a shell with a Wayland display and no X11 one (an agent's),
        # DisplayServerTests takes that for a display and the editor crashes in GetDisplayLayout (2027-01-01).
        if [[ -z ${DISPLAY:-} ]]; then unset WAYLAND_DISPLAY; fi
    fi
    mem_capped "$kind" unity "$@"
}
# The stamps of passing EditMode runs (tools/test-buckets.py; docs/dev-tools.md, "Test buckets"). The keys are taken
# from the files' contents before they are copied or read and again after the run: an edit, a landing or another plug-in
# in between leaves no stamp. A problem here is said and costs the stamp, never the run.
editmode_before=""
editmode_buckets() {   # <command> <its arguments...>
    local project_is=tree above_is=tree where=()
    if [[ ${FFXU_UNITY_SOURCE:-tree} == head ]]; then project_is=head; fi
    # a remote run sends the files above the project from HEAD too; here they are the checkout's own
    if [[ -n $remote_host ]]; then above_is=$project_is where=(--remote); fi
    python3 -I "$root/tools/test-buckets.py" --root "$root" --proven "$proven" --project "$project_is" --above "$above_is" \
        "${where[@]}" "$@"
}
editmode_begin() {   # <mode> <filter>
    editmode_before=""
    [[ $1 == EditMode ]] || return 0
    editmode_before=$(editmode_buckets begin-editmode --filter="$2") \
        || { printf 'EditMode: no stamps for this run (tools/test-buckets.py failed)\n' >&2; editmode_before=""; }
}
editmode_prove() {   # <filter> <results>
    [[ -n $editmode_before ]] || return 0
    editmode_buckets prove-editmode --filter="$1" --results="$2" --before="$editmode_before" \
        || printf 'EditMode: no stamps for this run (tools/test-buckets.py failed)\n' >&2
}
# With the Linux IL2CPP module installed (lane B78), the editor adds com.unity.toolchain.linux-x86_64-linux and
# com.unity.sdk.linux-x86_64 to Packages/manifest.json whenever it opens on the Linux target (its "automatic toolchain
# installation"), which rewrote every lane's manifest once the Hub was signed in. The project doesn't use them
# (FFXU_BACKEND=il2cpp builds without them): this environment variable is Unity's own switch for it.
export UNITY_DISABLE_LINUX_AUTO_TOOLCHAIN_INSTALLATION=1
# A batch editor starts a job worker per core whatever its CPU quota: about 30 runnable threads on this machine, which
# other projects' load gates count (2026-12-04, load 56). Batch runs need few: two by default.
jobs_args=(-job-worker-count "${FFXU_UNITY_JOB_WORKERS:-2}")
# The project folder may be open in someone's interactive editor (Unity refuses a
# second editor on one project). Then, or with FFXU_UNITY_MIRROR=1, editor runs use a
# mirror under .scratch/: the sources are copied in before each run (Library/ and the
# other caches stay with the mirror, so later runs are quick). Players and logs still
# land under .build/ and .scratch/. FFXU_UNITY_MIRROR=0 forces the live folder;
# FFXU_UNITY_SOURCE=head checks the committed HEAD instead of the working tree.
live_project_open() {
    local pid args i
    # Never pgrep -f (it can match this shell's own command line): inspect the Unity processes' exact arguments.
    for pid in $(pgrep -x Unity 2>/dev/null || true); do
        [[ -r /proc/$pid/cmdline ]] || continue
        args=()
        mapfile -d '' -t args < "/proc/$pid/cmdline" 2>/dev/null || continue
        for ((i=0; i+1<${#args[@]}; i++)); do
            [[ ${args[i]} == -projectpath && ${args[i+1]} == "$project" ]] && return 0
        done
    done
    return 1
}
use_mirror() {
    [[ ${FFXU_UNITY_SOURCE:-tree} == head ]] && return 0
    case ${FFXU_UNITY_MIRROR:-auto} in
        1) return 0 ;;
        0) return 1 ;;
        *) live_project_open ;;
    esac
}
sync_mirror() {
    local mirror="$scratch/unity-mirror/FFXUnity" source="$project" head="" warm_lib="$shared/.scratch/unity-mirror/FFXUnity/Library" warm_lock=0 warm_fd=0
    mkdir -p "$mirror"
    # A lane's mirror starts with the main tree's warm Library too (copy-on-write), not a full import. If the main
    # checkout's mirror is busy, skip the seed rather than copy caches mid-write.
    if [[ ! -d $mirror/Library && -d $warm_lib ]]; then
        if [[ -f $shared/.scratch/unity.lock ]]; then
            exec 7>"$shared/.scratch/unity.lock"
            if flock --shared --nonblock 7; then warm_lock=1; warm_fd=1; else exec 7>&-; fi
        else
            warm_lock=1
        fi
        if (( warm_lock )); then
            # Copy beside it and rename when complete: a copy cut short (killed, disk full) must not leave a partial
            # Library that the next run would take as seeded.
            rm -rf -- "$mirror"/Library.seed.*
            if cp -a --reflink=auto "$warm_lib" "$mirror/Library.seed.$$" 2>/dev/null; then
                mv -T -- "$mirror/Library.seed.$$" "$mirror/Library" 2>/dev/null || rm -rf -- "$mirror/Library.seed.$$"
            else
                rm -rf -- "$mirror/Library.seed.$$"
            fi
        fi
        (( warm_fd )) && exec 7>&- 2>/dev/null || true
    fi
    # FFXU_UNITY_SOURCE=head: the committed project at HEAD, without anyone's uncommitted
    # files (lanes share one tree; another lane's half-done file can break the compile).
    # The native plug-ins are not in git: they come from the working tree either way.
    if [[ ${FFXU_UNITY_SOURCE:-tree} == head ]]; then
        head=$(mktemp -d "$scratch/unity-head.XXXXXXXX")
        git -C "$root" archive HEAD unity/FFXUnity | tar -x -C "$head"
        mkdir -p -- "$head/unity/FFXUnity/Assets/FFXU/Plugins"   # HEAD may hold nothing beside the plug-in
        rsync -a --ignore-existing "$project/Assets/FFXU/Plugins/" "$head/unity/FFXUnity/Assets/FFXU/Plugins/"
        source="$head/unity/FFXUnity"
    fi
    rsync -a --delete "${mirror_excludes[@]}" "$source/" "$mirror/"
    [[ -n $head ]] && rm -rf "$head"
    printf 'Unity project is open elsewhere or a mirror was asked for: using %s\n' "$mirror" >&2
    project="$mirror"
}
# FFXU_BACKEND=il2cpp (lane B78). IL2CPP's Linux build compiles with Unity's pinned LLVM 15 and a glibc 2.35 sysroot,
# which Unity's packages com.unity.toolchain.linux-x86_64-linux and com.unity.sdk.linux-x86_64 unpack into its
# sysroot cache (~/.local/share/unity3d/cache/sysroots, or UNITY_SYSROOT_CACHE). The packages need a Hub sign-in and
# rewrite the manifest, so the project doesn't list them: Assets/FFXU/Editor/Il2CppHostToolchain.cs points the build
# at the payloads already in the cache (Unity's public Sysroot API; FFXU_IL2CPP_TOOLCHAIN, _LLVM, _SDK). They are
# there once a project on this machine has had the packages (a signed-in editor adds them); without them, stop here.
# This folder holds what that LLVM's ld.lld can't find on a newer distribution: libxml2.so.2 (Ubuntu 26.04 has
# libxml2.so.16; lld only links against it, it reads no XML when linking a player).
il2cpp_llvm=15.0.6_99c1b61e5651af630294cdd18fbd4d55900aad70f94c602c76b35989f0b571cf-1   # the packages' payload ids
il2cpp_sdk=2.35-134_667fbfcff5dbe4cfa16c1c12d90c48cb2796fa258b226528939b1e36ed5aac21-1  # (version 1.1.1)
il2cpp_host_toolchain() {
    local dir="$scratch/il2cpp-toolchain" libs xml
    local cache=${UNITY_SYSROOT_CACHE:-${XDG_DATA_HOME:-$HOME/.local/share}/unity3d/cache/sysroots}
    local llvm="$cache/llvm-linux-x64/$il2cpp_llvm" sdk="$cache/linux-x86_64/$il2cpp_sdk"
    if [[ ! -x $llvm/bin/clang++ || ! -x $llvm/bin/ld.lld || ! -d $sdk/x86_64-unity-linux-gnu/sysroot ]]; then
        printf 'IL2CPP: Unity'"'"'s LLVM and Linux sysroot are not in %s.\n' "$cache" >&2
        printf '  The packages com.unity.toolchain.linux-x86_64-linux and com.unity.sdk.linux-x86_64 1.1.1 put\n' >&2
        printf '  them there (a signed-in editor); see docs/dev-tools.md, "An IL2CPP player".\n' >&2
        exit 1
    fi
    rm -rf "$dir"; mkdir -p "$dir/lib"
    libs=$(ldconfig -p)   # read whole: a pipe into grep -q/awk exit breaks under pipefail (SIGPIPE)
    if ! grep -q 'libxml2\.so\.2 ' <<<"$libs"; then
        xml=$(awk '/libxml2\.so\.[0-9]+ .*x86-64/ {print $NF; exit}' <<<"$libs")
        [[ -n $xml ]] || { printf 'IL2CPP: no libxml2 on this machine (Unity'"'"'s ld.lld needs one).\n' >&2; exit 1; }
        ln -s "$xml" "$dir/lib/libxml2.so.2"
    fi
    export FFXU_IL2CPP_TOOLCHAIN=$dir FFXU_IL2CPP_LLVM=$llvm FFXU_IL2CPP_SDK=$sdk
    export LD_LIBRARY_PATH="$dir/lib${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}"
    printf 'IL2CPP toolchain: Unity'"'"'s LLVM %s and sysroot %s (from %s); compatibility libraries in %s\n' \
        "${il2cpp_llvm%%_*}" "${il2cpp_sdk%%_*}" "$cache" "$dir/lib"
}
# --- Remote editor host (lane B556): FFXU_UNITY_HOST=<ssh host> (x-left) -------------------------------------------
# Runs the editor on another box instead of here. The project is rsynced to a per-checkout folder on that host
# (the mirror's file set, Library/ kept warm there), one editor at a time under that host's own lock, and the
# player / test results / log come back. Unset, everything here is exactly the local path. See
# docs/dev-tools.md, "Building on x-left".
remote_host=${FFXU_UNITY_HOST:-}
# Lane B566. How long one editor run on the host may take, in seconds (0 = no limit): a cold x-left compile is
# about 20 min, so an hour by default; at the limit the host ends that run, and nothing else. After the host asks
# a run to end, FFXU_UNITY_REMOTE_KILL_GRACE seconds pass before it is killed. FFXU_UNITY_REMOTE_DISPLAY=1: the
# host gives the editor a private display (an Xvfb it starts and stops itself; an editor with no display server
# crashed on its first monitor question); 0: never. All three are read and checked by remote_settings_ok, at the
# start of a remote run, before anything is taken.
remote_timeout=3600 remote_kill_grace=20 remote_display=1
# The run on this side: this machine's slots are held only while the host's lock is too (remote_take_slots); the
# editor's environment on the host; the session's output, kept for a test (it has no log file of its own there).
remote_slot_options=() remote_env=() remote_slots_held=0 remote_session_log=""
remote_inherited_build="" remote_inherited_unity=""   # slots a caller handed down (a release): the caller's, never dropped here
remote_lock_command=$(_lock_command)
# BatchMode: never a password or host-key prompt to wait on. Keepalives: a connection that dies (the host went
# away) is noticed in about a minute instead of after TCP's own timeout.
remote_ssh_opts=(-o BatchMode=yes -o "ConnectTimeout=${FFXU_UNITY_SSH_TIMEOUT:-20}"
    -o ServerAliveInterval=15 -o ServerAliveCountMax=4)
# Every remote command line is built with this. ssh joins its arguments with spaces and the host's login shell
# (zsh on x-left) parses them again, so each argument is single-quoted: the one quoting bash and zsh read alike.
# bash's printf %q is not enough there: it leaves a leading `=` bare, and zsh turns `=ls` into /usr/bin/ls
# (review of B556).
remote_quote() {
    local a
    for a in "$@"; do printf "'%s' " "${a//\'/\'\\\'\'}"; done
}
remote_ssh() {
    local rc=0
    if [[ -n ${remote_session_log:-} ]]; then
        # The editor's session (remote_under_lock): its output is kept whole as well as shown, for the verdict.
        ssh "${remote_ssh_opts[@]}" "$@" </dev/null 2>&1 | tee -- "$remote_session_log" || rc=$?
    else
        ssh "${remote_ssh_opts[@]}" "$@" </dev/null || rc=$?
    fi
    (( rc != 255 )) || printf 'ssh to the editor host %s failed (no connection, no key or no host); unset FFXU_UNITY_HOST to run here.\n' "$1" >&2
    return "$rc"
}
# rsync reaches the host the same way (BatchMode: never a password or host-key prompt to wait on).
remote_rsync() { rsync -e "ssh ${remote_ssh_opts[*]}" "$@"; }
# A remote folder is a plain absolute path, three folders or more: rsync --delete mirrors the project into it, so
# it must never be `/`, relative, a top-level folder, or something a shell or rsync would read differently.
remote_path_ok() {
    [[ $1 =~ ^(/[A-Za-z0-9._+-]+){3,}$ && $1 != *'/../'* && $1 != *'/./'* && $1 != */.. && $1 != */. ]]
}
remote_path_refuse() {
    printf 'Remote run folders must be absolute paths of plain names (letters, digits, . _ + -), three folders or more; got %q. See FFXU_XLEFT_DIR and FFXU_XLEFT_BASE.\n' "$1" >&2
    return 2
}
remote_dir() {
    local dir=${FFXU_XLEFT_DIR:-${FFXU_XLEFT_BASE:-/data/shared}/ffxu-runs/$(basename -- "$root")}
    dir=${dir%/}
    remote_path_ok "$dir" || { remote_path_refuse "$dir"; return 2; }
    printf '%s\n' "$dir"
}
# One editor on the host, whatever checkout asks: one lock file for the whole host, in the box's shared runs root.
remote_lock_file() {
    local lock=${FFXU_XLEFT_BASE:-/data/shared}/ffxu-runs/.unity-host.lock
    remote_path_ok "$lock" || { remote_path_refuse "$lock"; return 2; }
    printf '%s\n' "$lock"
}
# What EditMode tests read above the project, as in a checkout (lane B566): native and docs sources, the tools and
# the C# game's fixtures (game/, 2026-12-21: AtelVmShadowTests found no atel-shadow.bin on x-left).
# Sent beside the project on the host, so a test that compares code with its sources or with the docs runs there as
# it does here (2026-12-20, without them: "native/ffx-unity-core/src/cheats.rs not found above .../project/Assets").
# Only the ones the checkout has are sent.
remote_source_trees=(native docs tools game)
remote_source_excludes=('--exclude' '/target/' '--exclude' '__pycache__/' '--exclude' '/*/bin/' '--exclude' '/*/obj/')
remote_rsync_src() {
    # The folder whose contents are the project: the working tree, or (FFXU_UNITY_SOURCE=head) the committed
    # project at HEAD, with the working tree's native plug-ins (they are not in git), as sync_mirror does.
    local head="" trees=()
    remote_cleanup_head   # a run that died since the last one may have left its export behind
    if [[ ${FFXU_UNITY_SOURCE:-tree} == head ]]; then
        head=$(mktemp -d "$scratch/unity-head.XXXXXXXX")
        for tree in "${remote_source_trees[@]}"; do
            if [[ -n $(git -C "$root" ls-tree --name-only HEAD -- "$tree") ]]; then trees+=("$tree"); fi
        done
        git -C "$root" archive HEAD unity/FFXUnity "${trees[@]}" | tar -x -C "$head"
        mkdir -p -- "$head/unity/FFXUnity/Assets/FFXU/Plugins"   # HEAD may hold nothing beside the plug-in
        rsync -a --ignore-existing "$project/Assets/FFXU/Plugins/" "$head/unity/FFXUnity/Assets/FFXU/Plugins/"
        printf '%s\n' "$head" > "$scratch/.remote-head-dir"
        printf '%s/unity/FFXUnity' "$head"
        return 0
    fi
    printf '%s' "$project"
}
remote_cleanup_head() {
    [[ -f $scratch/.remote-head-dir ]] || return 0
    local head
    head=$(cat "$scratch/.remote-head-dir" 2>/dev/null || true)
    # Only this checkout's own export folders are ever removed, whatever the pointer says.
    [[ -n $head && $head == "$scratch"/unity-head.* && -d $head ]] && rm -rf -- "$head"
    rm -f -- "$scratch/.remote-head-dir"
}
remote_sync() {
    local host=$1 dir=$2 src head="" base tree
    [[ -n $dir ]] || { remote_path_refuse "${dir:-empty}"; exit 2; }
    src=$(remote_rsync_src)
    [[ $src != "$project" ]] && head=$(cat "$scratch/.remote-head-dir")
    remote_ssh "$host" "mkdir -p -- $(remote_quote "$dir/project" "$dir/player" "$dir/scratch")" </dev/null || return
    remote_rsync -a --delete "${mirror_excludes[@]}" "$src/" "$host:$dir/project/" || return
    # The trees tests read above the project, beside it there as in a checkout: the working tree's, or HEAD's
    # with the project from HEAD.
    base=${head:-$root}
    for tree in "${remote_source_trees[@]}"; do
        [[ -d $base/$tree ]] || continue
        remote_rsync -a --delete "${remote_source_excludes[@]}" "$base/$tree/" "$host:$dir/$tree" || return
    done
    [[ -n $head ]] && rm -rf -- "$head" && rm -f -- "$scratch/.remote-head-dir"
    printf 'Remote project synced to %s:%s/project (Library kept warm there)\n' "$host" "$dir" >&2
}
# A remote run holds nothing on this machine while it waits for the host (lane B566): remote_wait_lock waits with
# short ssh probes that take no slot, and this machine's build and Unity slots are taken only once the host's lock is
# free (remote_prepare), so a local build may use them meanwhile. They stay with the run until it ends, as with a
# local one. The project sync sits between "seen free" and "taken", and another job may take the host's lock in that
# time: a run that then finds the lock held gives the slots back for its wait (review of B566), so they are never
# held by a run that only waits.
# The host's editor lock is taken by the shell that runs the editor, inside the editor's own ssh session, so it is
# held for exactly the editor run and freed when that shell ends, whatever happens to the caller: nothing on the
# host is told when its ssh client dies (a remote process outlives it), so no other process may hold the lock on
# the editor's behalf. The wait for the lock is done from here, with short ssh probes that never take the
# exclusive lock themselves: a caller killed while it waits (a stopped lane, a timeout) leaves nothing on the host
# and starts no editor nobody is waiting for. A run whose caller dies keeps its editor until it ends by itself or
# reaches the time limit, which ends it on the host (remote_host_script).
# 0: the lock is free. 75: another job holds it. 255: ssh failed (remote_ssh has said so). Any other code: the host
# could not be probed (no flock there, the runs folder cannot be made), which is said once and ends the run: a probe
# that cannot run must never be read as "held" (it would spin, an ssh a second, and say another job is to blame).
remote_waited=0 remote_seen_holder=0   # seconds the last wait took; whether it saw another job holding the lock
remote_wait_lock() {
    local lock=$1 wait=0 rc=0 holder started=0
    local probe='lock=$1
        mkdir -p -- "${lock%/*}"
        exec 9>"$lock"
        flock --shared --wait "$2" 9; rc=$?
        (( rc == 1 )) || exit "$rc"   # 0: free. 1: held. Anything else: the lock could not be looked at.
        cat -- "$lock.holder" 2>/dev/null || true
        exit 75'
    remote_waited=0 remote_seen_holder=0
    while :; do
        holder="" rc=0
        holder=$(remote_ssh "$remote_host" "bash -c $(remote_quote "$probe") probe $(remote_quote "$lock" "$wait")" </dev/null) || rc=$?
        if (( rc == 0 )); then
            if (( remote_seen_holder )); then
                remote_waited=$((SECONDS - started))
                (( remote_waited > 0 )) || remote_waited=1
                printf 'The editor lock on %s is free after %ss.\n' "$remote_host" "$remote_waited" >&2
            fi
            return 0
        fi
        if (( rc != 75 )); then
            (( rc == 255 )) || printf 'Could not look at the editor lock %s on %s (exit %s): the host needs bash and flock.\n' "$lock" "$remote_host" "$rc" >&2   # (255: remote_ssh said so)
            return "$rc"
        fi
        if (( ! remote_seen_holder )); then
            remote_seen_holder=1 started=$SECONDS
            remote_give_slots_back   # never wait for the host on this machine's slots (taken before the sync: review of B566)
            _lock_log queued unity-host.lock - - - "$remote_lock_command"
        fi
        printf 'Waiting for the other Unity job on %s (held by: %s)...\n' "$remote_host" "${holder:-?}" >&2
        wait=25
    done
}
# The one script the host runs, sent as one quoted argument (the same door as every other remote word):
#   bash -c script unity-on-host lock who rdir limit grace display [NAME=value ...] -- unity arguments...
# It takes the host lock without blocking and exits 75 when it lost the race for it: the caller then waits again.
# It owns the whole run (lane B566):
#   - the time limit: an editor still running `limit` seconds after it started is ended (TERM, then KILL `grace`
#     seconds later), and the script exits 124. limit 0 = no limit. A cold x-left compile takes about 20 min.
#   - the display: with display=1 it starts a private Xvfb for the editor and stops it at the end (displayfd: the
#     server picks a free display number itself). An editor with no display server at all crashed on the first
#     monitor question (2026-12-20). No Xvfb there, or it fails: said once, the editor runs without one.
#   - its own end: whatever ends the script after it took the lock (the editor's end, the limit, a signal, an
#     error of its own) ends what is left of the run and stops the display, by PID.
#   - what is "this run's": the editor's command line and everything it starts, found by exact PID and never by
#     name. Two things name a process as the run's: it is the CLI or below it by parent links, or it carries this
#     run's marker, an environment variable every child inherits (it still names an editor whose parent is gone,
#     and a PID given to another process meanwhile is not mistaken for ours). Trackmania and other users'
#     processes on the host are never touched.
#   - the lock: this script's alone. The editor does not inherit the descriptor, so the lock is free the moment
#     the script ends, after everything of the run is gone.
# Exit status: the editor's own; 124 at the time limit; 129/130/143 when the script itself got HUP/INT/TERM.
remote_host_script=$(cat <<'EOF'
set -euo pipefail
lock=$1 who=$2 rdir=$3 limit=$4 grace=$5 wantdisplay=$6
shift 6
while [[ $# -gt 0 && $1 != -- && $1 == *=* ]]; do export "$1"; shift; done   # the editor's environment
if [[ ${1:-} == -- ]]; then shift; fi   # the rest: the unity CLI's arguments, one each
mkdir -p -- "${lock%/*}" "$rdir/scratch"
exec 9>"$lock"
flock --exclusive --nonblock 9 || exit 75
# A note goes to the caller's output. A caller that is gone (a lane that was stopped) may leave a pipe nobody reads:
# a note that cannot be written is lost and that is all. It never ends this script before its clean-up (PIPE is
# ignored for that one write alone; the editor starts with the disposition it always had).
note() { trap '' PIPE; printf 'unity-on-host: %s: %s\n' "$who" "$*" >&2 || true; trap - PIPE; }
alive() { local s=""; read -r -d '' s 2>/dev/null < "/proc/$1/stat" || true; [[ -n $s && ${s##*) } != Z* ]]; }
# The run's processes, one PID a line in `members`: what is left of the run (zombies are not alive).
marked() {
    local e
    # (2>/dev/null first: the environment of a process of this user that is not dumpable may not be read)
    while IFS= read -r -d '' e; do if [[ $e == "$marker" ]]; then return 0; fi; done 2>/dev/null < "/proc/$1/environ" || true
    return 1
}
scan() {
    local -A parent=() own=()
    local pid ppid state more=1
    while read -r pid ppid state; do
        [[ $state != Z* ]] || continue
        parent[$pid]=$ppid
    done < <(ps -eo pid=,ppid=,stat=)
    if [[ -n $cli && -n ${parent[$cli]:-} ]]; then own[$cli]=1; fi   # (a finished CLI that is not reaped yet is a zombie: nobody's)
    while read -r pid _; do
        if marked "$pid"; then own[$pid]=1; fi
    done < <(ps -u "$(id -u)" -o pid=,ppid=)
    while (( more )); do
        more=0
        for pid in "${!parent[@]}"; do
            if [[ -z ${own[$pid]:-} && -n ${own[${parent[$pid]}]:-} ]]; then own[$pid]=1; more=1; fi
        done
    done
    members=""
    for pid in "${!own[@]}"; do members="$members$pid "; done
}
# Ends what is left of the run: $1 seconds for it to leave by itself (a finished run's helpers), then TERM, then
# after $2 seconds KILL. Only PIDs scan() names, read again before each signal.
end_run() {
    local settle=$1 after=$2 i list="" pid
    local end=$((SECONDS + settle))
    while (( SECONDS < end )); do
        scan
        if [[ -z $members ]]; then return 0; fi
        sleep 0.1
    done
    scan
    if [[ -z $members ]]; then return 0; fi
    note "ending what is left of the run: ${members% }"
    for pid in $members; do kill -TERM "$pid" 2>/dev/null || true; done
    end=$((SECONDS + after))
    while (( SECONDS < end )); do
        scan
        if [[ -z $members ]]; then return 0; fi
        sleep 0.1
    done
    scan
    if [[ -n $members ]]; then
        note "still there ${after}s after TERM: killing ${members% }"
        for pid in $members; do kill -KILL "$pid" 2>/dev/null || true; done
    fi
    return 0
}
stop_xvfb() {
    local i
    [[ -n $xvfb ]] || return 0
    kill "$xvfb" 2>/dev/null || true
    for ((i = 0; i < 30; i++)); do
        if ! alive "$xvfb"; then break; fi
        sleep 0.1
    done
    kill -KILL "$xvfb" 2>/dev/null || true
    wait "$xvfb" 2>/dev/null || true
    xvfb=""
}
# Whatever ends this script from here on (the editor's end, the limit, a signal, an error of this script's own),
# nothing of the run outlives it and the private display is stopped. Armed before anything of the run is started:
# a failure between the display's start and the editor's would leave the display running (review of B566).
cli="" xvfb="" marker="FFXU_UNITY_RUN=$$-$(date +%s)-$RANDOM" members="" settle=5 after=10
finish() {
    local rc=$?
    trap - EXIT
    trap '' TERM INT HUP   # the clean-up is not cut short: it ends the run by PID and stops the display
    if [[ -n $cli ]] && ! alive "$cli"; then wait "$cli" 2>/dev/null || true; fi   # a dead CLI is reaped here: a zombie is nobody's
    end_run "$settle" "$after" || true
    stop_xvfb || true
    exit "$rc"
}
trap finish EXIT
trap 'settle=0; after=$grace; exit 143' TERM
trap 'settle=0; after=$grace; exit 130' INT
trap 'settle=0; after=$grace; exit 129' HUP
# The private display. Started before the marker exists, so it is never taken for the editor's.
if [[ $wantdisplay == 1 ]]; then
    if command -v Xvfb >/dev/null 2>&1; then
        displayfile=$rdir/scratch/xvfb-display
        : > "$displayfile"
        Xvfb -displayfd 3 -screen 0 1920x1080x24 -nolisten tcp 3>"$displayfile" > "$rdir/scratch/xvfb.log" 2>&1 9>&- &
        xvfb=$!
        number=""
        for ((i = 0; i < 100; i++)); do
            number=$(tr -d ' \n' < "$displayfile" 2>/dev/null || true)
            if [[ $number =~ ^[0-9]+$ ]]; then break; fi
            if ! alive "$xvfb"; then break; fi
            sleep 0.05
        done
        if [[ $number =~ ^[0-9]+$ ]]; then
            export DISPLAY=":$number"
            note "private display :$number (Xvfb PID $xvfb) for this run"
        else
            kill "$xvfb" 2>/dev/null || true; wait "$xvfb" 2>/dev/null || true; xvfb=""
            note "Xvfb did not start (see $rdir/scratch/xvfb.log): the editor runs without a display"
        fi
    else
        note "no Xvfb on this host: the editor runs without a display"
    fi
fi
export FFXU_UNITY_RUN=${marker#*=}
# The editor: a child of this script, without the lock's descriptor. Its output goes on to the caller as it comes.
nice -n 15 unity "$@" 9>&- &
cli=$!
printf '%s (PID %s, since %s; run %s)\n' "$who" "$cli" "$(date '+%H:%M')" "${marker#*=}" > "$lock.holder"
started=$SECONDS timed_out=0 status=0
while alive "$cli"; do
    if (( limit > 0 && SECONDS - started >= limit )); then timed_out=1; break; fi
    sleep 0.25
done
if (( timed_out )); then
    status=124 settle=0 after=$grace   # first: the note is written before anything of the run is ended
    note "the editor (PID $cli) did not end within ${limit}s: ending this run (raise FFXU_UNITY_REMOTE_TIMEOUT for a cold compile)"
else
    status=0
    wait "$cli" || status=$?
fi
exit "$status"
EOF
)
# Take this machine's slots for a remote run, or give them back: only ever while the host's editor lock is known
# free (remote_prepare and a lost race in remote_under_lock), never while the run waits for that lock. A slot a
# caller handed down (a release runs this script inside its build slot: FFXU_BUILD_LOCKED) is the caller's: it is
# neither dropped nor taken a second time (with one build slot that second take would wait for the caller for ever).
# The history says acquired once per take and released at each give-back and at the end.
remote_take_slots() {
    if (( remote_slots_held == 1 )); then return 0; fi
    remote_inherited_build=${FFXU_BUILD_LOCKED:-} remote_inherited_unity=${FFXU_UNITY_LOCKED:-}
    take_build_lock "${remote_slot_options[@]}"
    take_unity_lock
    take_light_lock
    remote_slots_held=1
    _lock_log acquired unity-host.lock - "${remote_waited:-0}" - "${remote_lock_command}"
}
remote_drop_slots() {
    drop_light_lock
    [[ -n $remote_inherited_unity ]] || drop_unity_lock
    [[ -n $remote_inherited_build ]] || drop_build_lock
}
remote_give_slots_back() {
    if (( remote_slots_held != 1 )); then return 0; fi
    remote_slots_held=0
    remote_drop_slots
    _lock_log released unity-host.lock - - - "${remote_lock_command}"
}
# A remote run's turn, once the host's editor lock is free: this machine's slots (kept until the run ends), then
# the run's own preparation on the host: the project sync, and for `build` and `test` the source stamped as synced
# (the host's re-saves never come home), as the mirror does; `build` also takes the Linux player's hashes before
# the editor. $1 = build, test, or anything else for the sync alone.
remote_prepare() {
    local kind=$1
    remote_wait_lock "$(remote_lock_file)" || return $?
    remote_take_slots
    if [[ $kind == test ]]; then editmode_begin "${mode:-}" "${filter:-}"; fi
    remote_sync "$remote_host" "$(remote_dir)" || return $?
    case $kind in
        build)
            pre_editor_inputs=$(project_inputs_hash)
            pre_player_full=$(player_full_inputs_hash)
            pre_player_scripts=$(source_cs_hash)
            ;;
        test) pre_editor_inputs=$(project_inputs_hash) ;;
    esac
}
remote_settings_ok() {
    local rc=0
    remote_timeout=${FFXU_UNITY_REMOTE_TIMEOUT-3600}
    remote_kill_grace=${FFXU_UNITY_REMOTE_KILL_GRACE-20}
    remote_display=${FFXU_UNITY_REMOTE_DISPLAY-1}
    [[ $remote_timeout =~ ^[0-9]+$ ]] || { printf 'FFXU_UNITY_REMOTE_TIMEOUT: seconds, a whole number (0 = no limit); got %q.\n' "$remote_timeout" >&2; rc=2; }
    [[ $remote_kill_grace =~ ^[1-9][0-9]*$ ]] || { printf 'FFXU_UNITY_REMOTE_KILL_GRACE: seconds, a whole number above 0; got %q.\n' "$remote_kill_grace" >&2; rc=2; }
    [[ $remote_display == 0 || $remote_display == 1 ]] || { printf 'FFXU_UNITY_REMOTE_DISPLAY: 1 (a private display for the editor) or 0; got %q.\n' "$remote_display" >&2; rc=2; }
    if (( rc == 2 )); then return 2; fi
    return 0
}
# Run the editor CLI on the host under its lock and return its exit status (the remote_host_script's; 255 means ssh
# itself failed). $1 = who, for the host's holder file and notes; the rest: the CLI's arguments. Losing the race for
# the lock is retried a few times and no more: an exit status is a number an editor could return too, and the loop
# must end whatever keeps happening. On a lost race this machine's slots go back until the host is free again.
# A loss does not count when the wait before it saw another job holding the lock (a race that was lost fairly:
# queued lanes take the host one after another, and the slowest of six must not be the one told to go away). What
# counts is losing again and again with nobody ahead: a host whose script exits 75 for its own reason.
remote_under_lock() {
    local who=$1 rdir rc=0 tries=0
    rdir=$(remote_dir)
    shift
    while :; do
        remote_wait_lock "$(remote_lock_file)" || return $?
        if (( remote_seen_holder )); then tries=0; fi
        remote_take_slots
        rc=0
        remote_session_log=${session_log:-}
        remote_ssh "$remote_host" "bash -c $(remote_quote "$remote_host_script") unity-on-host $(remote_quote "$(remote_lock_file)" "$who" "$rdir" "$remote_timeout" "$remote_kill_grace" "$remote_display" "${remote_env[@]}" -- "$@")" </dev/null || rc=$?
        remote_session_log=""
        if (( rc != 75 )); then break; fi
        remote_give_slots_back
        (( ++tries < 5 )) || break
    done
    if (( rc == 75 )); then
        printf 'Kept losing the race for the editor lock on %s (5 times); another job is always ahead. Try again later.\n' "$remote_host" >&2
        return 1
    fi
    case $rc in
        124) printf 'FAIL: the editor on %s did not end within %ss (FFXU_UNITY_REMOTE_TIMEOUT): the host ended that run'"'"'s processes and freed its lock. A cold compile there takes about 20 min.\n' "$remote_host" "$remote_timeout" >&2 ;;
        129|130|143) printf 'FAIL: the session that ran the editor on %s was cut off (exit %s): the host ended that run'"'"'s processes and freed its lock.\n' "$remote_host" "$rc" >&2 ;;
    esac
    return "$rc"
}
# Whether the editor's words say it crashed: what report_editor_crash quotes. $1 = the log, or empty.
editor_crashed() {
    [[ -n ${1:-} && -f $1 ]] || return 1
    grep -qE '^(Caught fatal signal|Crash!!!|Obtained [0-9]+ stack frames)' -- "$1" 2>/dev/null
}
# A crashed editor says so in its own output before it dies. $1 = where its words are (the editor log, or the
# session's output for a test), $2 = what ran. Prints the crash line and the frames that name our code, so the
# verdict says why without opening anything. Nothing is printed when there was no crash.
report_editor_crash() {
    local log=$1 what=$2
    editor_crashed "$log" || return 0
    printf 'FAIL: the Unity editor crashed (%s). Its own words, from %s:\n' "$what" "$log" >&2
    # One awk per question and no `| head`: under pipefail a producer that head cuts short fails (a write to a closed
    # pipe), and that ended the run in the middle of this report, with exit 2.
    awk '/^(Caught fatal signal|Crash!!!|Obtained [0-9]+ stack frames)/ { if (n++ < 3) print }' -- "$log" >&2 || true
    awk '/^#[0-9]+ / { n++; if ((n <= 3 || $0 ~ /FFXU/) && shown < 10) { print; shown++ } if (n > 400) exit }' \
        -- "$log" >&2 || true
    awk '/^Error: Tests failed: Unity process stopped with signal/ { print; exit }' -- "$log" >&2 || true
    return 0
}
# What a test run's results XML says before its tests are read: complete, missing or 0 bytes (the editor never
# wrote it), or unfinished (the editor died, or was ended, mid-write). $1 = the file; $2 = what ran; $3 = the log or
# session output to quote a crash from. Prints the verdict line for the three bad cases.
results_verdict() {
    local results=$1 what=$2 log=$3
    # Missing and 0 bytes are one case: a run's results file is made (empty) before its editor starts, so a 0-byte
    # file is all an editor that wrote nothing leaves too.
    if [[ ! -s $results ]]; then
        printf 'FAIL: %s wrote no results XML (missing or 0 bytes): the editor ended before it wrote one (a compile error, a crash, no editor sign-in on the host), or died as it started to write one.\n' "$what" >&2
    elif ! grep -q '</test-run>' -- "$results" 2>/dev/null; then
        printf 'FAIL: %s wrote an unfinished results XML (no closing test-run tag): the editor died or was ended mid-run.\n' "$what" >&2
    else
        return 0
    fi
    report_editor_crash "$log" "$what"
    return 1
}
# Run one editor method on the host under its lock. $1 = method, $2 = the local log path, $3 = the success marker
# the log must carry. The editor log comes home over rsync whatever happened, so the caller judges by it as the
# local path does.
remote_run_method() {
    local method=$1 log=$2 expect=$3 host=$remote_host dir rproj rlog rplayer status=0
    dir=$(remote_dir); rproj="$dir/project"; rlog="$dir/scratch/$(basename -- "$log")"; rplayer="$dir/player"
    remote_env=(UNITY_DISABLE_LINUX_AUTO_TOOLCHAIN_INSTALLATION=1 "FFXU_PLAYER_DIR=$rplayer" "FFXU_BACKEND=${FFXU_BACKEND:-mono}"
        "FFXU_RELEASE=${FFXU_RELEASE:-0}")
    remote_under_lock "$(basename -- "$root"): $method" run "$rproj" --log-file "$rlog" --no-tail -- -nographics "${jobs_args[@]}" \
        -executeMethod "FFXU.Editor.BuildChecks.$method" || status=$?
    remote_rsync -a "$host:$rlog" "$log" 2>/dev/null || true
    grep -E 'FFXU (compile|build|generated|settings|graphics)|error CS[0-9]+' "$log" 2>/dev/null || true
    if grep -qE 'error CS[0-9]+' "$log" 2>/dev/null; then return 1; fi
    if (( status != 0 )); then
        report_editor_crash "$log" "$method on $host"
        return "$status"
    fi
    if ! grep -qE "^FFXU $expect" "$log" 2>/dev/null; then
        printf 'Remote Unity exited without reporting completion; see %s\n' "$log" >&2
        return 1
    fi
    return 0
}
remote_fetch_player() {
    local host=$1 dir=$2 base=$FFXU_PLAYER_DIR new old=""
    [[ -n $dir ]] || { remote_path_refuse "${dir:-empty}"; exit 2; }
    mkdir -p -- "$base"
    # The new player is fetched beside the old one and swapped in whole: a fetch cut short (killed, network) must
    # not leave a half player where the build state still says a good one is (review of B556). A cut-short fetch
    # cannot run its own clean-up, so the next one removes what it left (builds are serialised machine-wide).
    rm -rf -- "$base"/linux64.fetch.* 2>/dev/null || true
    new=$(mktemp -d "$base/linux64.fetch.XXXXXXXX")
    if ! remote_rsync -a "$host:$dir/player/linux64/" "$new/"; then
        rm -rf -- "$new"; return 1
    fi
    if [[ ! -x $new/FFXUnity.x86_64 || ! -d $new/FFXUnity_Data/Managed ]]; then
        printf 'No complete player came back from %s:%s/player/linux64\n' "$host" "$dir" >&2
        rm -rf -- "$new"; return 1
    fi
    [[ -e $base/linux64 ]] && old=$base/linux64.old.$$ && mv -- "$base/linux64" "$old"
    mv -- "$new" "$base/linux64"
    if [[ -n $old ]]; then rm -rf -- "$old"; fi
}
# The results XML comes home over the fetched file, never over the caller's own empty placeholder (mktemp made one
# before the run): when nothing comes home, no file is left, and the verdict says "no results XML" where it would
# otherwise read a 0-byte one (lane B566).
remote_fetch_results() {
    local host=$1 dir=$2 results=$3 new name
    name=$(basename -- "$results")
    new=$(mktemp -d "$scratch/fetch-results.XXXXXXXX")
    if remote_rsync -a "$host:$dir/scratch/$name" "$new/" 2>/dev/null; then
        mv -f -- "$new/$name" "$results"
    else
        rm -f -- "$results"   # nothing came home: not an empty file, so it is not read as a 0-byte one
    fi
    rm -rf -- "$new"
}
run_method() {
    local log="$scratch/unity-$1.log" status=0
    # A unique log avoids stale compiler diagnostics and keeps concurrent callers
    # from deleting the previous invocation's log while waiting for the lock.
    log=$(mktemp "$log.XXXXXXXX")
    if [[ -n $remote_host ]]; then
        printf 'Unity Editor log (remote %s): %s\n' "$remote_host" "$log"
        remote_run_method "$1" "$log" "$2"
        return $?
    fi
    printf 'Unity Editor log: %s\n' "$log"
    editor run "$project" --log-file "$log" --no-tail -- -nographics "${jobs_args[@]}" \
        -executeMethod "FFXU.Editor.BuildChecks.$1" || status=$?
    grep -E 'FFXU (compile|build|generated|settings|graphics)|error CS[0-9]+' "$log" || true
    if grep -qE 'error CS[0-9]+' "$log"; then
        return 1
    fi
    if (( status != 0 )); then
        return "$status"
    fi
    if ! grep -qE "^FFXU $2" "$log"; then
        printf 'Unity exited without reporting completion; see %s\n' "$log" >&2
        return 1
    fi
}
# The quick check's lock: one dotnet build per checkout, with no machine-wide build or Unity slot. Editor commands
# take it too (after their heavy slots), so a dotnet build never races an editor over the same project files/Temp.
take_light_lock() {
    [[ ${FFXU_LIGHT_LOCKED:-} == 1 ]] && return 0
    mkdir -p "$scratch"
    exec 8>"$scratch/quickbuild.lock"
    if ! flock --exclusive --nonblock 8; then
        printf 'Waiting for the other quick build in this checkout (%s/.scratch/quickbuild.lock)...\n' "$scratch" >&2
        flock --exclusive 8
    fi
    FFXU_LIGHT_LOCKED=1
    trap unity_exit EXIT
}
drop_light_lock() {
    [[ ${FFXU_LIGHT_LOCKED:-} == 1 ]] || return 0
    flock --unlock 8 2>/dev/null || true
    exec 8>&-
    unset FFXU_LIGHT_LOCKED
}
unity_exit() {
    trap - EXIT
    remote_cleanup_head 2>/dev/null || true
    remote_give_slots_back 2>/dev/null || true   # a remote run's slots: only its own (a caller's stay the caller's)
    drop_light_lock 2>/dev/null || true
    build_lock_exit 2>/dev/null || true
}
# A stamp for the generated .csproj files. It covers what can change Unity's generated project contents: the source
# file set, asmdef/asmref/rsp files, the package resolution and the project settings. Editing a .cs file does not make
# a csproj stale (the file is compiled in place); adding or removing one does. The stamp lives outside the Unity
# project, keyed by its path, so a mirror can be re-synced without losing it.
project_state_file() {
    printf '%s/project-state/%s.csproj.state\n' "$scratch" "$(printf '%s' "$project" | sha256sum | cut -c1-20)"
}
project_inputs_hash() {
    python3 -I - "$project" <<'PY'
import hashlib, pathlib, sys
root = pathlib.Path(sys.argv[1])
h = hashlib.sha256()
def add(label, path, contents):
    h.update(label.encode() + b"\0" + path.encode() + b"\0")
    if contents:
        h.update(pathlib.Path(path).read_bytes() if pathlib.Path(path).is_absolute() else (root / path).read_bytes())
        h.update(b"\0")
assets = root / "Assets"
files = []
if assets.is_dir():
    for p in assets.rglob("*"):
        if not p.is_file():
            continue
        rel = p.relative_to(root).as_posix()
        # Unity ignores dot-files and folders ending in ~.
        parts = p.relative_to(assets).parts
        if any(part.startswith(".") or part.endswith("~") for part in parts):
            continue
        if p.suffix in (".cs", ".asmdef", ".asmref") or p.name in ("csc.rsp", "mcs.rsp", "smcs.rsp"):
            files.append((rel, p))
for rel, p in sorted(files):
    add("source", rel, p.suffix != ".cs")
for rel in ("Packages/manifest.json", "Packages/packages-lock.json", "ProjectSettings/ProjectSettings.asset",
            "ProjectSettings/ProjectVersion.txt"):
    p = root / rel
    if p.is_file():
        add("project", rel, True)
    else:
        add("missing", rel, False)
print(h.hexdigest())
PY
}
project_artifacts_hash() {
    (cd -- "$project" && find . -maxdepth 1 -type f \( -name '*.csproj' -o -name '*.sln' \) -printf '%P\n' | LC_ALL=C sort | while read -r f; do sha256sum -- "$f"; done) | sha256sum | cut -c1-20
}
generated_projects_hash() {
    (cd -- "$project" && find . -maxdepth 1 -type f -name '*.csproj' -printf '%f\n' | LC_ALL=C sort) | sha256sum | cut -c1-20
}
project_asmdefs_covered() {
    python3 -I - "$project" <<'PY'
import json, pathlib, sys
root = pathlib.Path(sys.argv[1])
assets = root / "Assets"
missing = []
if assets.is_dir():
    for p in sorted(assets.rglob("*.asmdef")):
        parts = p.relative_to(assets).parts
        if any(part.startswith(".") or part.endswith("~") for part in parts):
            continue
        try:
            name = json.loads(p.read_text()).get("name") or p.stem
        except Exception as e:
            print(f"{p.relative_to(root)}: {e}")
            sys.exit(2)
        if not (root / (name + ".csproj")).is_file():
            missing.append(name)
if missing:
    print(", ".join(missing))
    sys.exit(1)
PY
}
# A full player build does not necessarily regenerate the IDE's csproj files. Check that they actually contain every
# C# source, not only that their file set and stamp are unchanged: otherwise a new source can be absent from the
# quick/scripts-only compile while the stamp claims it is covered (the player build itself is still correct).
project_sources_covered() {
    python3 -I - "$project" <<'PY'
import pathlib, sys
import xml.etree.ElementTree as ET
root = pathlib.Path(sys.argv[1])
assets = root / "Assets"
sources = set()
if assets.is_dir():
    for p in assets.rglob("*.cs"):
        parts = p.relative_to(assets).parts
        if any(part.startswith(".") or part.endswith("~") for part in parts):
            continue
        sources.add(p.relative_to(root).as_posix())
compiled = set()
for path in root.glob("*.csproj"):
    try:
        tree = ET.parse(path).getroot()
    except (ET.ParseError, OSError) as e:
        print(f"{path.name}: {e}")
        sys.exit(2)
    for item in tree.iter():
        if item.tag.rsplit("}", 1)[-1] != "Compile":
            continue
        include = item.attrib.get("Include", "").replace("\\", "/")
        if include:
            compiled.add(include)
missing = sorted(sources - compiled)
if missing:
    shown = ", ".join(missing[:3])
    if len(missing) > 3:
        shown += f" (+{len(missing) - 3} more)"
    print(shown)
    sys.exit(1)
PY
}
write_csproj_state() {
    local inputs=${1:-} state tmp
    [[ -n $inputs ]] || inputs=$(project_inputs_hash)
    state=$(project_state_file)
    mkdir -p -- "$(dirname -- "$state")"
    tmp=$state.$$
    {
        printf 'project %s\n' "$project"
        printf 'inputs %s\n' "$inputs"
        printf 'projects %s\n' "$(generated_projects_hash)"
        printf 'artifacts %s\n' "$(project_artifacts_hash)"
    } > "$tmp" || return $?
    mv -f -- "$tmp" "$state"
}
# After an editor run, make the next quick check self-healing: if Unity regenerated a complete project set, stamp it
# for the source that was synced into the project. Without this, a csproj rewrite by one editor would send every
# later check back through the editor.
stamp_project_files() {
    local inputs=${1:-}
    [[ -f $project/FFXU.Runtime.csproj && -f $project/FFXUnity.sln ]] || return 0
    project_asmdefs_covered >/dev/null 2>&1 || return 0
    project_sources_covered >/dev/null 2>&1 || return 0
    write_csproj_state "$inputs"
}
project_files_current() {
    project_stale_reason=""
    local state recorded_project="" recorded_inputs="" recorded_projects="" recorded_artifacts="" key value current
    state=$(project_state_file)
    if [[ ! -f $state ]]; then
        project_stale_reason="no project-file stamp (run tools/unity.sh csproj)"
        return 1
    fi
    while read -r key value; do
        case $key in
            project) recorded_project=$value ;;
            inputs) recorded_inputs=$value ;;
            projects) recorded_projects=$value ;;
            artifacts) recorded_artifacts=$value ;;
        esac
    done < "$state"
    if [[ $recorded_project != "$project" ]]; then
        project_stale_reason="the project-file stamp belongs to another folder"
        return 1
    fi
    if [[ ! -f $project/FFXU.Runtime.csproj || ! -f $project/FFXUnity.sln ]]; then
        project_stale_reason="generated solution/projects are missing"
        return 1
    fi
    current=$(generated_projects_hash)
    if [[ $current != "$recorded_projects" ]]; then
        project_stale_reason="the generated project file set changed"
        return 1
    fi
    if ! current=$(project_asmdefs_covered); then
        project_stale_reason="the generated projects do not cover every asmdef (${current:-unreadable asmdef})"
        return 1
    fi
    current=$(project_artifacts_hash)
    if [[ $current != "$recorded_artifacts" ]]; then
        project_stale_reason="a generated project file changed since csproj"
        return 1
    fi
    current=$(project_inputs_hash)
    if [[ $current != "$recorded_inputs" ]]; then
        project_stale_reason="source files, asmdefs, packages or project settings changed"
        return 1
    fi
    # The input hash proves the stamp is for this source set; it cannot prove the csproj files actually contain it.
    if ! current=$(project_sources_covered); then
        project_stale_reason="the generated projects do not cover every C# source (${current:-unreadable project})"
        return 1
    fi
    # The projects compile against Library/ScriptAssemblies, Library/PackageCache and the editor's own DLLs. A checkout
    # without them (a Library not imported or not seeded yet, another editor version) would fail with CS0006/CS0246:
    # a false compile error, not a reason to stop. Use the editor then.
    if ! current=$(project_references_present); then
        project_stale_reason="referenced assemblies are missing ($current); the editor imports them"
        return 1
    fi
    return 0
}
project_references_present() {
    python3 -I - "$project" <<'PY'
import pathlib, re, sys
root = pathlib.Path(sys.argv[1])
missing = []
for proj in sorted(root.glob("*.csproj")):
    for hint in re.findall(r"<HintPath>([^<]+)</HintPath>", proj.read_text(errors="replace")):
        path = pathlib.Path(hint.replace("\\", "/"))
        if not (path if path.is_absolute() else root / path).is_file():
            missing.append(hint)
if missing:
    print(f"{len(missing)}, e.g. {missing[0]}")
    sys.exit(1)
PY
}
# MSBuild decides what to recompile by file times, not contents. A source that changes but keeps an older time (the
# HEAD copy is untarred with commit times; rsync -a and cp -a keep the source's times) would be skipped and an old
# FFXU.*.dll would make "compile ok" a false pass (review of B105: a broken file with an older time passed). Record
# each input's hash after a dotnet build and give any file whose contents differ from that record the current time,
# so MSBuild sees it as changed. $1: "touch" (before a build) or "record" (after a successful one).
dotnet_inputs_sync() {
    python3 -I - "$1" "$project" "$scratch/project-state/$(printf '%s' "$project" | sha256sum | cut -c1-20).dotnet-inputs" <<'PY'
import hashlib, json, os, pathlib, sys
mode, root, record = sys.argv[1], pathlib.Path(sys.argv[2]), pathlib.Path(sys.argv[3])
files = [p for p in root.glob("*.csproj")] + [p for p in root.glob("*.sln")]
assets = root / "Assets"
if assets.is_dir():
    for p in assets.rglob("*"):
        if p.is_file() and (p.suffix in (".cs", ".rsp", ".asmdef", ".asmref")):
            files.append(p)
now = {p.relative_to(root).as_posix(): hashlib.sha256(p.read_bytes()).hexdigest() for p in files}
if mode == "touch":
    try:
        old = json.loads(record.read_text())
    except Exception:
        old = {}
    for rel, digest in now.items():
        if old.get(rel) != digest:
            os.utime(root / rel)
else:
    record.parent.mkdir(parents=True, exist_ok=True)
    tmp = record.with_name(record.name + ".%d" % os.getpid())
    tmp.write_text(json.dumps(now))
    tmp.replace(record)
PY
}
dotnet_build_projects() {
    local start=$SECONDS count=0 status=0
    dotnet_inputs_sync touch
    if [[ -f $project/FFXUnity.sln ]]; then
        count=$(find "$project" -maxdepth 1 -type f -name '*.csproj' | wc -l)
        if (( count == 0 )); then
            printf 'No generated project files; run tools/unity.sh csproj.\n' >&2
            return 1
        fi
        "$root/tools/capped.sh" nice -n 15 dotnet build "$project/FFXUnity.sln" --nologo --verbosity quiet \
            --disable-build-servers -maxcpucount:1 -p:LangVersion=9.0 || status=$?
    else
        local file
        for file in "$project"/*.csproj; do
            [[ -f $file ]] || continue
            count=$((count + 1))
            "$root/tools/capped.sh" nice -n 15 dotnet build "$file" --nologo --verbosity quiet \
                --disable-build-servers -maxcpucount:1 -p:LangVersion=9.0 || { status=$?; break; }
        done
        if (( count == 0 )); then
            printf 'Missing %s; run tools/unity.sh csproj.\n' "$project/FFXU.Runtime.csproj" >&2
            return 1
        fi
    fi
    (( status == 0 )) || return "$status"
    dotnet_inputs_sync record
    printf 'FFXU compile ok (dotnet: %s projects, %ss)\n' "$count" "$((SECONDS - start))"
}
# Compile a player's managed assemblies with the exact defines Unity used for the full player (Library/Bee's
# player input, saved beside the build state). The generated editor csprojs define UNITY_EDITOR; compiling them
# unchanged produces a Runtime.dll that references UnityEditor.CoreModule and fails in a player.
dotnet_build_player_assemblies() {
    local managed=$1 out=$2 obj=$3 defines_file=$4 name file defs count=0 status=0 start=$SECONDS
    local plan
    rm -rf -- "$out" "$obj"
    mkdir -p -- "$out" "$obj"
    # A generated csproj is an editor project: it has UNITY_EDITOR defines and its ProjectReferences form a graph.
    # Compile only the player's assemblies, in dependency order, with BuildProjectReferences=false. That keeps
    # each assembly's own defines and obj directory from propagating to its references, and avoids the circular
    # ResolveProjectReferences graph MSBuild reports when a top-level project and its references share one obj.
    plan=$obj/build-order.txt
    if ! python3 -I - "$managed" "$project" > "$plan" <<'PY'
import glob, os, sys
import xml.etree.ElementTree as ET
managed, project = sys.argv[1:3]
targets = {}
for dll in glob.glob(os.path.join(managed, "*.dll")):
    name = os.path.splitext(os.path.basename(dll))[0]
    file = os.path.join(project, name + ".csproj")
    if os.path.isfile(file):
        targets[name] = file
refs = {name: set() for name in targets}
for name, file in targets.items():
    try:
        root = ET.parse(file).getroot()
    except (ET.ParseError, OSError) as e:
        print(f"{file}: {e}", file=sys.stderr)
        sys.exit(2)
    for item in root.iter():
        if item.tag.rsplit('}', 1)[-1] != "ProjectReference":
            continue
        include = item.attrib.get("Include", "").replace("\\", "/")
        ref = os.path.splitext(os.path.basename(include))[0]
        if ref in targets:
            refs[name].add(ref)
while targets:
    for name in sorted(targets):
        if refs[name].isdisjoint(targets):
            print(name)
            del targets[name]
            break
    else:
        print("circular player assembly references: " + ", ".join(sorted(targets)), file=sys.stderr)
        sys.exit(3)
PY
    then
        printf 'Could not determine the player assembly build order.\n' >&2
        return 75
    fi
    while read -r name; do
        [[ -n $name ]] || continue
        file=$project/$name.csproj
        defs=$(python3 -I - "$defines_file" "$name" <<'PY'
import json, sys
with open(sys.argv[1]) as f:
    defines = json.load(f)
print(";".join(defines.get(sys.argv[2], [])))
PY
)
        if [[ -z $defs ]]; then
            printf 'No player compilation defines recorded for %s; a full build is required.\n' "$name" >&2
            return 75
        fi
        count=$((count + 1))
        "$root/tools/capped.sh" nice -n 15 dotnet build "$file" --nologo --verbosity quiet \
            --disable-build-servers -maxcpucount:1 -p:LangVersion=9.0 -p:BuildProjectReferences=false \
            -p:DefineConstants="${defs//;/%3B}" -p:OutputPath="$out/" \
            -p:BaseIntermediateOutputPath="$obj/$name/" -p:IntermediateOutputPath="$obj/$name/" \
            || { status=$?; break; }
        if [[ ! -f $out/$name.dll ]]; then
            printf 'Player dotnet build did not produce %s.\n' "$out/$name.dll" >&2
            return 1
        fi
    done < "$plan"
    if (( count == 0 )); then
        printf 'No player managed assemblies matched the generated projects.\n' >&2
        return 75
    fi
    (( status == 0 )) || return "$status"
    printf 'FFXU compile ok (player dotnet: %s assemblies, %ss)\n' "$count" "$((SECONDS - start))"
}
# 0 = compiled, 1 = a real compiler error (do not fall back), 75 = the quick path is unavailable/stale.
quick_check() {
    local log status
    if ! command -v dotnet >/dev/null; then
        project_stale_reason=".NET SDK not found"
        return 75
    fi
    if ! project_files_current; then return 75; fi
    printf 'Quick compile: dotnet over the generated project files (no build or Unity slot)\n'
    log=$(mktemp "$scratch/unity-quickcheck.XXXXXXXX.log")
    set -o pipefail
    dotnet_build_projects 2>&1 | tee "$log"
    status=${PIPESTATUS[0]}
    if (( status == 0 )); then return 0; fi
    if grep -qE 'error (CS|MSB)[0-9]+' "$log"; then
        printf 'Quick compile found compiler errors; see %s\n' "$log" >&2
        return 1
    fi
    project_stale_reason="dotnet could not run the generated projects"
    return 75
}
# Player builds: a full player is reused when only C# file contents changed. The full-input hash is everything
# that changes the player's data (source file set, asmdefs, packages, project settings and non-C# assets); the
# script hash is the C# contents. When only the latter differs, dotnet rebuilds the generated projects and the
# changed managed DLLs are copied into the existing Mono player. Any other change takes the full Unity build.
player_state_file() {
    printf '%s/player-builds/%s.state\n' "$scratch" "$(printf '%s' "${FFXU_PLAYER_DIR}/linux64" | sha256sum | cut -c1-20)"
}
player_defines_file() { printf '%s.defines.json\n' "$(player_state_file)"; }
# The player's compiler defines are not the editor's: an editor-generated csproj defines UNITY_EDITOR and includes
# test assemblies. Unity records the exact player compilation in Library/Bee/*P-inputdata.json during a full build;
# keep it beside the build state so a scripts-only rebuild uses the same defines.
write_player_defines() {
    python3 -I - "$project" "$(player_defines_file)" <<'PY'
import glob, json, os, sys
project, out = sys.argv[1:3]
files = glob.glob(os.path.join(project, "Library", "Bee", "*P-inputdata.json"))
if not files:
    sys.exit(1)
path = max(files, key=os.path.getmtime)
with open(path) as f:
    data = json.load(f)["ScriptCompilationBuildProgram.Data.ScriptCompilationData"]
defines = {a["Name"]: a.get("Defines", []) for a in data["Assemblies"] if a.get("Name")}
if "FFXU.Runtime" not in defines:
    sys.exit(2)
with open(out, "w") as f:
    json.dump(defines, f)
PY
}
source_cs_hash() {
    (cd -- "$project" && find Assets -type f -name '*.cs' -print0 2>/dev/null | LC_ALL=C sort -z | xargs -0 -r sha256sum) | sha256sum | cut -c1-40
}
player_full_inputs_hash() {
    {
        project_inputs_hash
        python3 -I - "$project" <<'PY'
import hashlib, pathlib, sys
root = pathlib.Path(sys.argv[1])
assets = root / "Assets"
h = hashlib.sha256()
# Every project setting changes the player (quality levels, graphics APIs, the scene list, tags and layers, input), not
# only ProjectSettings.asset; project_inputs_hash covers that one and the packages.
settings = root / "ProjectSettings"
if settings.is_dir():
    for p in sorted(settings.iterdir()):
        if p.is_file():
            h.update(b"settings\0" + p.name.encode() + b"\0" + p.read_bytes() + b"\0")
if assets.is_dir():
    for p in sorted(assets.rglob("*")):
        if not p.is_file() or p.suffix == ".cs":
            continue
        parts = p.relative_to(assets).parts
        if any(part.startswith(".") or part.endswith("~") for part in parts):
            continue
        rel = p.relative_to(root).as_posix()
        h.update(rel.encode() + b"\0")
        with p.open("rb") as f:
            for chunk in iter(lambda: f.read(1024 * 1024), b""):
                h.update(chunk)
        h.update(b"\0")
print(h.hexdigest())
PY
    } | sha256sum | cut -c1-40
}
standalone_backend() {
    awk '/^[[:space:]]*scriptingBackend:/{f=1; next} f && /^[^ ]/{exit} f && /Standalone:/{print $2; exit}' \
        "$project/ProjectSettings/ProjectSettings.asset" 2>/dev/null || printf '0\n'
}
write_player_build_state() {
    local full=$1 scripts=$2 state tmp
    state=$(player_state_file)
    mkdir -p -- "$(dirname -- "$state")"
    tmp=$state.$$
    {
        printf 'project %s\n' "$project"
        printf 'platform linux64\n'
        printf 'release %s\n' "${FFXU_RELEASE:-0}"
        printf 'backend %s\n' "$(standalone_backend)"
        printf 'ffxu-backend %s\n' "${FFXU_BACKEND:-mono}"
        printf 'full %s\n' "$full"
        printf 'scripts %s\n' "$scripts"
    } > "$tmp" && mv -f -- "$tmp" "$state"
    write_player_defines || rm -f -- "$(player_defines_file)"
}
# 0 = the player was updated (or already was current), 1 = a compiler error, 75 = use the full Unity build.
# The caller holds the quick lock and has synced the mirror when it uses one.
try_scripts_only_build() {
    local state recorded_project="" platform="" release="" backend="" ffxu_backend="" full="" scripts="" key value
    local current_full current_scripts log status out managed base src copied=0 dll
    scripts_only_reason=""
    if [[ ${FFXU_UNITY_SOURCE:-tree} == head ]]; then
        scripts_only_reason="a HEAD build is always made in full"
        return 75
    fi
    if [[ ${FFXU_RELEASE:-0} == 1 ]]; then
        scripts_only_reason="release-flavor defines need the full Unity build"
        return 75
    fi
    if [[ -n ${FFXU_BACKEND:-} && ${FFXU_BACKEND:-} != mono ]]; then
        scripts_only_reason="the $FFXU_BACKEND backend needs the full Unity build"
        return 75
    fi
    state=$(player_state_file)
    if [[ ! -f $state ]]; then
        scripts_only_reason="no earlier full player build is recorded"
        return 75
    fi
    while read -r key value; do
        case $key in
            project) recorded_project=$value ;;
            platform) platform=$value ;;
            release) release=$value ;;
            backend) backend=$value ;;
            ffxu-backend) ffxu_backend=$value ;;
            full) full=$value ;;
            scripts) scripts=$value ;;
        esac
    done < "$state"
    if [[ $recorded_project != "$project" || $platform != linux64 || $release != "${FFXU_RELEASE:-0}" ]]; then
        scripts_only_reason="the recorded player was made for another project, platform or build flavour"
        return 75
    fi
    # FFXU_BACKEND=il2cpp builds an IL2CPP player while ProjectSettings stays Mono (B78): a state from before this
    # field, or from an IL2CPP build, is not a Mono player.
    if [[ $(standalone_backend) != 0 || $backend != 0 || $ffxu_backend != mono ]]; then
        scripts_only_reason="only the Mono backend can be patched scripts-only"
        return 75
    fi
    if [[ ! -x ${FFXU_PLAYER_DIR}/linux64/FFXUnity.x86_64 || ! -d ${FFXU_PLAYER_DIR}/linux64/FFXUnity_Data/Managed ]]; then
        scripts_only_reason="the previous Linux player is incomplete"
        return 75
    fi
    if ! project_files_current; then
        scripts_only_reason="the generated project files are stale ($project_stale_reason)"
        return 75
    fi
    current_full=$(player_full_inputs_hash)
    if [[ $current_full != "$full" ]]; then
        scripts_only_reason="assets, asmdefs, packages or project settings changed"
        return 75
    fi
    current_scripts=$(source_cs_hash)
    if [[ $current_scripts == "$scripts" ]]; then
        printf 'FFXU build linux64: up to date (no C# change since the last player build)\n'
        return 0
    fi
    # A dotnet compile is not Unity's player compile, even with the player's defines: Unity post-processes the IL
    # (ILPostProcessor: FFXU.Runtime gains __JobReflectionRegistrationOutput__* for the Burst ComputeLocalsJob, named
    # in RuntimeInitializeOnLoads.json) and writes the player's RuntimeInitializeOnLoads.json, ScriptingAssemblies.json
    # and lib_burst_generated.so from the compiled code. Copying DLLs keeps the old lists: a new or renamed
    # [RuntimeInitializeOnLoadMethod] never runs in the patched player, and job registration is gone (review of B105).
    # Off unless asked for; the "up to date" reuse above is safe and stays.
    if [[ ${FFXU_UNITY_PATCH_DLLS:-0} != 1 ]]; then
        scripts_only_reason="C# changed; patching the player's DLLs is off (no Unity IL post-processing or startup lists)"
        return 75
    fi
    printf '%s\n' 'Scripts-only build (FFXU_UNITY_PATCH_DLLS=1): new [RuntimeInitializeOnLoadMethod]s and Burst jobs' \
        'will not be registered in this player.' >&2
    if ! command -v dotnet >/dev/null; then
        scripts_only_reason=".NET SDK not found"
        return 75
    fi
    if [[ ! -f $(player_defines_file) ]]; then
        scripts_only_reason="no player compiler defines are recorded; a full build is required"
        return 75
    fi
    printf 'Scripts-only build: compiling the changed C# and patching the existing Mono player\n'
    log=$(mktemp "$scratch/unity-scripts-only.XXXXXXXX.log")
    managed=${FFXU_PLAYER_DIR}/linux64/FFXUnity_Data/Managed
    out=$project/Temp/player-bin
    set -o pipefail
    dotnet_build_player_assemblies "$managed" "$out" "$project/Temp/player-obj" "$(player_defines_file)" 2>&1 | tee "$log"
    status=${PIPESTATUS[0]}
    if (( status != 0 )); then
        if grep -qE 'error (CS|MSB)[0-9]+' "$log"; then
            printf 'Scripts-only build found compiler errors; see %s\n' "$log" >&2
            return 1
        fi
        scripts_only_reason="dotnet could not build the player assemblies"
        return 75
    fi
    if [[ ! -f $out/FFXU.Runtime.dll ]]; then
        printf 'Scripts-only build: no FFXU.Runtime.dll in the dotnet output\n' >&2
        return 1
    fi
    for dll in "$out"/*.dll; do
        [[ -f $dll ]] || continue
        if grep -aq 'UnityEditor' "$dll"; then
            printf 'Scripts-only build: %s still references UnityEditor; refusing to patch the player\n' "${dll##*/}" >&2
            return 1
        fi
    done
    # Every FFXU assembly the full player has must come out of the quick build. A missing one means the generated
    # solution did not cover the source (e.g. a stale csproj), and patching the others would ship a mixed player.
    for dll in "$managed"/FFXU.*.dll "$managed"/MoonSharp.Interpreter.dll; do
        [[ -f $dll ]] || continue
        base=${dll##*/}
        if [[ ! -f $out/$base ]]; then
            scripts_only_reason="the quick build did not produce $base"
            return 75
        fi
    done
    for dll in "$managed"/*.dll "$managed"/*.pdb; do
        [[ -f $dll ]] || continue
        base=${dll##*/}
        src=$out/$base
        [[ -f $src ]] || continue
        cp -f -- "$src" "$dll.tmp" && mv -f -- "$dll.tmp" "$dll" || return 1
        if [[ $dll == *.dll ]]; then copied=$((copied + 1)); fi
    done
    if (( copied == 0 )); then
        printf 'Scripts-only build: no managed DLL matched the player\n' >&2
        return 1
    fi
    write_player_build_state "$current_full" "$current_scripts"
    printf 'FFXU build linux64: Succeeded (scripts-only: %s managed DLLs updated)\n' "$copied"
    return 0
}

main() {
    local cmd=${1:-} mode filter_args results watchdog status pre_csproj_inputs="" pre_editor_inputs=""
    local build_mode pre_player_full pre_player_scripts rdir rresults editor_status cut
    local check_mode=${FFXU_UNITY_CHECK_MODE:-auto}
    [[ $check_mode =~ ^(auto|quick|editor)$ ]] || { printf 'FFXU_UNITY_CHECK_MODE: auto, quick or editor\n' >&2; exit 2; }
    mkdir -p "$scratch" "$shared/.scratch"
    export FFXU_PLAYER_DIR="${FFXU_PLAYER_DIR:-$root/.build/player}"
    # A remote run's folders are checked here, once, before any lock or sync: an empty or odd remote folder must
    # stop the run (rsync --delete mirrors the project into it) and never reach the host. Explicit exits: this must
    # hold with `set -e` off too (main called in a `||` context: the tests do, any library user may).
    if [[ -n $remote_host && $cmd != quickbuild ]]; then
        remote_dir >/dev/null || exit 2
        remote_lock_file >/dev/null || exit 2
        remote_settings_ok || exit 2
    fi
    # the .NET SDK for quickbuild: PATH, else ~/tools/dotnet-sdk-*
    if ! command -v dotnet >/dev/null; then
        for sdk in "$HOME"/tools/dotnet-sdk-1[0-9]; do
            if [[ -x $sdk/dotnet ]]; then export PATH="$sdk:$PATH" DOTNET_ROOT="$sdk"; break; fi
        done
    fi
    case $cmd in
        check)
            [[ $# == 1 ]] || usage
            if [[ -n $remote_host ]]; then
                # Remote editor host (B556): no local quick compile (the host has no dotnet SDK), so check means
                # the editor there. The host's lock serialises the box; this machine's slots are taken only once
                # that lock is free (remote_prepare), so a local build is not held behind a wait for x-left (B566).
                remote_slot_options=()
                remote_prepare check || exit $?
                run_method CompileAll 'compile ok'
                remote_cleanup_head
                exit 0
            fi
            if [[ $check_mode != editor ]]; then
                take_light_lock
                if use_mirror; then sync_mirror; fi
                status=0
                quick_check || status=$?
                if (( status == 0 )); then exit 0; fi
                if (( status != 75 )); then exit "$status"; fi
                if [[ $check_mode == quick ]]; then
                    printf 'Quick compile unavailable: %s (FFXU_UNITY_CHECK_MODE=quick)\n' "$project_stale_reason" >&2
                    exit 1
                fi
                printf 'Quick compile unavailable (%s): falling back to the Unity editor (build and Unity slots).\n' \
                    "$project_stale_reason" >&2
                drop_light_lock
            fi
            take_build_lock
            take_unity_lock
            take_light_lock
            if use_mirror; then
                sync_mirror
                pre_editor_inputs=$(project_inputs_hash)
            fi
            run_method CompileAll 'compile ok'
            stamp_project_files "$pre_editor_inputs"
            ;;
        quickbuild)
            [[ $# == 1 ]] || usage
            command -v dotnet >/dev/null || { printf '.NET SDK is required on PATH.\n' >&2; exit 1; }
            take_light_lock
            # Bring the mirror's sources to this caller's tree (or HEAD) first: another lane's sync since this caller's
            # csproj would otherwise be what gets compiled (a false pass).
            if use_mirror; then sync_mirror; fi
            if ! project_files_current; then
                printf 'quickbuild: warning: %s; run tools/unity.sh csproj if it misses new files.\n' "$project_stale_reason" >&2
            fi
            dotnet_build_projects
            ;;
        csproj)
            [[ $# == 1 ]] || usage
            if [[ -n $remote_host ]]; then
                # Generated project files are per-machine (their paths), so a remote csproj run regenerates the
                # host's copy only; the local stamp is untouched. Fetch them back only into the host tree.
                remote_slot_options=()
                remote_prepare csproj || exit $?
                run_method GenerateProjectFiles 'generated project files'
                remote_cleanup_head
                exit 0
            fi
            take_build_lock
            take_unity_lock
            take_light_lock
            if use_mirror; then
                sync_mirror
                # The mirror's ProjectSettings/Library may be re-saved by the editor. Stamp the source as synced,
                # not the editor's re-save: the next check syncs the same source back.
                pre_csproj_inputs=$(project_inputs_hash)
            fi
            run_method GenerateProjectFiles 'generated project files'
            write_csproj_state "$pre_csproj_inputs"
            ;;
        build)
            [[ $# -eq 2 || ( $2 == linux64 && $# -eq 3 && ( $3 == --scripts-only || $3 == --full ) ) ]] || usage
            export FFXU_RELEASE="${FFXU_RELEASE:-0}"
            case $2 in win64|linux64) ;; *) usage ;; esac
            build_mode=${FFXU_UNITY_BUILD_MODE:-auto}
            if (( $# == 3 )); then
                case $3 in --scripts-only) build_mode=scripts-only ;; --full) build_mode=full ;; esac
            fi
            [[ $build_mode =~ ^(auto|full|scripts-only)$ ]] || { printf 'FFXU_UNITY_BUILD_MODE: auto, full or scripts-only\n' >&2; exit 2; }
            if [[ $2 == win64 && $build_mode == scripts-only ]]; then
                printf 'scripts-only builds are for Linux Mono players only.\n' >&2; exit 2
            fi
            if [[ -n $remote_host && $2 == win64 ]]; then
                # B556 scope is the Linux player on the host; a Windows build there would also need its player
                # fetched home. Refuse rather than build here under a remote name or leave it on the host.
                printf 'build win64 on a remote editor host (%s) is not supported in lane B556; build win64 here or linux64 there.\n' "$remote_host" >&2
                exit 2
            fi
            if [[ -n $remote_host && ${FFXU_BACKEND:-mono} == il2cpp ]]; then
                # B556 scope: Mono players on the host (the brief's native plug-in is built here; Rust/IL2CPP
                # toolchains on the host are a follow-up). Stop here, before any lock or sync, rather than build
                # the wrong thing (review of B556: this came after the locks, a full rsync and two tree hashes).
                printf 'FFXU_BACKEND=il2cpp on a remote editor host (%s) is not supported in lane B556; build Mono there or IL2CPP here.\n' "$remote_host" >&2
                exit 2
            fi
            if [[ -n $remote_host && $build_mode != full ]]; then
                # Remote editor host (B556): scripts-only patching compiles against the local generated projects,
                # which a remote build does not produce here. Force the remote full build below.
                printf 'Remote build (%s): scripts-only reuse is local-only; building in full on the host.\n' "$remote_host" >&2
                build_mode=full
            fi
            # A test player reuses the last full Linux player when only C# changed: no build slot, editor or Unity slot.
            if [[ $2 == linux64 && $build_mode != full ]]; then
                take_light_lock
                if use_mirror; then sync_mirror; fi
                status=0
                try_scripts_only_build || status=$?
                if (( status == 0 )); then exit 0; fi
                if (( status == 1 )); then exit 1; fi
                if [[ $build_mode == scripts-only ]]; then
                    printf 'Scripts-only build unavailable: %s (FFXU_UNITY_BUILD_MODE=scripts-only)\n' "$scripts_only_reason" >&2
                    exit 1
                fi
                printf 'Scripts-only build unavailable (%s): full Unity build.\n' "$scripts_only_reason" >&2
                drop_light_lock
            fi
            if [[ -n $remote_host ]]; then
                # The remote project is the mirror's counterpart: same file set, Library kept warm on the host.
                # This machine's slots are taken once the host's lock is free (remote_prepare), and the source is
                # stamped as synced (the host's re-saves never come home), as the mirror does.
                remote_slot_options=()
                remote_prepare build || exit $?
            else
                take_build_lock
                take_unity_lock
                take_light_lock
                if use_mirror; then
                    sync_mirror
                    pre_editor_inputs=$(project_inputs_hash)
                fi
                if [[ $2 == linux64 && -n $pre_editor_inputs ]]; then
                    # A mirror is re-synced from the same source before the next build, so stamp the source as synced.
                    pre_player_full=$(player_full_inputs_hash)
                fi
                # The C# the editor compiles is the C# before it starts: Unity never re-saves .cs files, and a lane
                # that edits C# while its build runs must not have the next build called "up to date" (review of B105).
                if [[ $2 == linux64 ]]; then pre_player_scripts=$(source_cs_hash); fi
            fi
            # FFXU_BACKEND=il2cpp (lane B78): this build only uses IL2CPP (BuildChecks.BackendForThisBuild); the
            # project, every other build and tools/release.sh stay on Mono. Linux only: the Windows IL2CPP module
            # isn't installed.
            backend=${FFXU_BACKEND:-mono}
            case $backend in
                mono) ;;
                il2cpp) [[ $2 == linux64 ]] || { printf 'FFXU_BACKEND=il2cpp: linux64 only.\n' >&2; exit 2; } ;;
                *) printf 'FFXU_BACKEND=%s: use mono or il2cpp.\n' "$backend" >&2; exit 2 ;;
            esac
            export FFXU_BACKEND=$backend
            if [[ $backend == il2cpp ]]; then
                il2cpp_host_toolchain
                # The editor saves ProjectSettings.asset with the IL2CPP backend while it builds, and
                # BackendForThisBuild saves it again (Mono, with explicit IL2CPP fields) after: put the file back
                # as it was, also when the editor dies mid-build, so a live tree or mirror never stays on IL2CPP
                # for the next (Mono) build. Keep unity_exit's lock cleanup in the EXIT trap too.
                settings_asset="$project/ProjectSettings/ProjectSettings.asset"
                cp -p -- "$settings_asset" "$scratch/il2cpp-ProjectSettings.asset"
                trap 'cp -p -- "$settings_asset" "$scratch/il2cpp-ProjectSettings.asset"; unity_exit' EXIT
            fi
            case $2 in
                win64)
                    run_method BuildWindows64 'build win64: Succeeded'
                    stamp_project_files "$pre_editor_inputs"
                    ;;
                linux64)
                    run_method BuildLinux64 'build linux64: Succeeded'
                    if [[ -n $remote_host ]]; then
                        # The player is built on the host (remote_run_method set its FFXU_PLAYER_DIR there):
                        # bring it home so every caller here (xleft.sh sync, release.sh) sees the same folder.
                        remote_fetch_player "$remote_host" "$(remote_dir)"
                        printf 'Player fetched from %s:%s/player/linux64\n' "$remote_host" "$(remote_dir)" >&2
                    fi
                    # IL2CPP leaves its generated C++ and symbols beside the player (hundreds of MB, not for
                    # shipping): move them out of the player folder, so tools/xleft.sh sync copies only the player.
                    for kept in "$FFXU_PLAYER_DIR"/linux64/*_BackUpThisFolder_ButDontShipItWithYourGame; do
                        [[ -d $kept ]] || continue
                        rm -rf "$FFXU_PLAYER_DIR/linux64-il2cpp-symbols"
                        mv "$kept" "$FFXU_PLAYER_DIR/linux64-il2cpp-symbols"
                        printf 'IL2CPP symbols and generated C++: %s\n' "$FFXU_PLAYER_DIR/linux64-il2cpp-symbols"
                    done
                    stamp_project_files "$pre_editor_inputs"
                    if [[ -z $pre_editor_inputs ]]; then
                        # The live project may be re-saved by Unity (settings assets, ProjectSettings). Stamp what
                        # the next build will see, not the pre-editor bytes, or every build would look like an
                        # asset change and fall back to a full player.
                        pre_player_full=$(player_full_inputs_hash)
                    fi
                    write_player_build_state "$pre_player_full" "$pre_player_scripts"
                    if [[ -n $remote_host ]]; then remote_cleanup_head; fi
                    ;;
            esac
            ;;
        test)
            mode=${2:-EditMode}
            filter=${3:-}
            [[ $# -le 3 && ( $mode == EditMode || $mode == PlayMode ) ]] || usage
            # A filtered test is a small job: it goes before builds already waiting for a slot.
            remote_slot_options=()
            if [[ -n $filter ]]; then remote_slot_options=(--small); fi
            if [[ -n $remote_host ]]; then
                # The slots are taken once the host's lock is free (remote_prepare), never before the wait for it.
                remote_prepare test || exit $?
            else
                take_build_lock "${remote_slot_options[@]}"
                take_unity_lock
                take_light_lock
                editmode_begin "$mode" "$filter"
                if use_mirror; then
                    sync_mirror
                    pre_editor_inputs=$(project_inputs_hash)
                fi
            fi
            filter_args=()
            if [[ -n $filter ]]; then filter_args=(--filter "$filter"); fi
            results=$(mktemp --suffix=.xml "$scratch/unity-$mode.XXXXXXXX")
            printf '%s results: %s\n' "$mode" "$results"
            # Unity sometimes writes its results and then hangs in shutdown, holding the machine-wide lock (2026-12-04:
            # nine minutes, every lane queued behind it). Once the results file stops growing, give the editor
            # FFXU_UNITY_EXIT_GRACE seconds (default 120) to exit, then end it. Only the editor whose command line names
            # this run's results file. A remote run has its own: the host's script ends the run at its time limit.
            # The editor is found by that command line among all processes, whatever its name (lane B566: looked for by
            # the name Unity, which the editor started through the CLI does not have, the watchdog saw none and left;
            # 2026-12-20 a hung one held its checkout's editor lock for 12 minutes until it was ended by hand).
            watchdog=""
            if [[ -z $remote_host ]]; then
                (
                    grace=${FFXU_UNITY_EXIT_GRACE:-120} size=-1 still=0 sleeper=""
                    # Its sleeps are children it waits for, and TERM ends it and them: ended from below, it leaves
                    # no sleep behind (one lived on for up to 10 s after every local test).
                    trap 'kill "${sleeper:-}" 2>/dev/null || true; exit 0' TERM
                    pause() { sleep 10 & sleeper=$!; wait "$sleeper" 2>/dev/null || true; sleeper=""; }
                    ours() {
                        local dir pid
                        for dir in /proc/[0-9]*; do
                            pid=${dir#/proc/}
                            # Not this watchdog, nor its parent, nor the helpers it starts for this very look.
                            [[ $pid != "$BASHPID" && $pid != "$PPID" ]] || continue
                            case $(cat "$dir/comm" 2>/dev/null || true) in grep|tr|sleep) continue ;; esac
                            if { tr '\0' '\n' 2>/dev/null < "$dir/cmdline" || true; } | grep -qxF -- "$results"; then
                                printf '%s ' "$pid"
                            fi
                        done
                        return 0
                    }
                    while :; do
                        pause
                        pids=$(ours)
                        now=$(stat -c %s -- "$results" 2>/dev/null || echo 0)
                        if [[ $now -gt 0 && $now == "$size" ]]; then still=$((still + 10)); else still=0; fi
                        size=$now
                        if [[ $now -eq 0 ]] || ! grep -q '</test-run>' -- "$results" 2>/dev/null; then
                            [[ -z $pids && $now -gt 0 ]] && break
                            continue
                        fi
                        [[ -z $pids ]] && break
                        if [[ $still -ge $grace ]]; then
                            printf 'tools/unity.sh: the editor wrote %s but has not exited after %ss; ending it (PID %s)\n' \
                                "$results" "$grace" "$pids" >&2
                            : > "$results.hung"   # from here on the editor's exit status says nothing about the run
                            # mem-guard.sh is ended with it, and can't say this any more
                            if mem_oom_killed $pids; then : > "$results.oom"; fi
                            kill $pids 2>/dev/null || true; pause
                            pids=$(ours)
                            [[ -n $pids ]] && kill -9 $pids 2>/dev/null || true
                            break
                        fi
                    done
                ) &
                watchdog=$!
            fi
            status=0
            verdict_log="" what="the $mode test here"
            if [[ -n $remote_host ]]; then
                # Remote test (B556): the editor runs on the host under the host's lock (remote_under_lock); the
                # results XML, on the host under the same basename, is fetched home before judging, exactly as a
                # build's editor log is. The session's output is kept too: a test has no editor log of its own on
                # the host, and a crashed editor says so only there.
                rdir=$(remote_dir)
                rresults="$rdir/scratch/$(basename -- "$results")"
                session_log=$(mktemp "$scratch/unity-$mode.XXXXXXXX.log")
                printf 'Unity Editor output (remote %s): %s\n' "$remote_host" "$session_log"
                verdict_log=$session_log what="the $mode test on $remote_host"
                remote_env=(UNITY_DISABLE_LINUX_AUTO_TOOLCHAIN_INSTALLATION=1)
                remote_under_lock "$(basename -- "$root"): test $mode" test "$rdir/project" --mode "$mode" \
                    ${filter:+"--filter" "$filter"} --output "$rresults" -- -nographics "${jobs_args[@]}" || status=$?
                remote_fetch_results "$remote_host" "$rdir" "$results"
                remote_cleanup_head
            else
                FFXU_MEM_OOM_FILE="$results.oom" \
                    editor test "$project" --mode "$mode" "${filter_args[@]}" --output "$results" -- -nographics "${jobs_args[@]}" \
                    || status=$?
            fi
            if [[ -n $watchdog ]]; then
                kill "$watchdog" 2>/dev/null || true
                wait "$watchdog" 2>/dev/null || true
            fi
            # Did the kernel (out of memory) or somebody else cut into the run? tools/mem-guard.sh leaves a file when it
            # saw that; where it can't see (no scope, a remote host) it is an exit 137 that the watchdog didn't cause.
            cut=0 editor_status=1
            if [[ -e $results.oom || ( $status == 137 && ! -e $results.hung ) ]]; then cut=1; fi
            rm -f -- "$results.oom" "$results.hung"
            if (( cut )); then
                status=137
                printf 'FAIL: %s was cut into from outside (exit 137: out of memory, or ended by hand): its results do not count\n' "$what" >&2
                results_verdict "$results" "$what" "$verdict_log" || true
            # A finished run whose editor had to be ended still has its results: judge by the file (below).
            elif [[ $status -ne 0 ]] && grep -q '</test-run>' -- "$results" 2>/dev/null; then
                editor_status=$status status=0
            elif [[ $status -ne 0 ]]; then
                # No complete results and the editor's own end: one FAIL line says so whatever its status (review of
                # B566: a compile error came home as its status alone). A crash keeps its own line, and a run that
                # the time limit or a lost session ended (124, 129, 130, 143) said FAIL already.
                if [[ $status == 124 || $status == 129 || $status == 130 || $status == 143 ]] \
                        || editor_crashed "$verdict_log"; then
                    report_editor_crash "$verdict_log" "$what"
                else
                    results_verdict "$results" "$what" "$verdict_log" || true
                fi
            fi
            if [[ $status == 0 ]]; then
                # The editor said all is well: its results XML must say so too. One that is missing, 0 bytes or
                # unfinished is no pass (lane B566: a crashed editor came home as exit 0 with nothing to judge).
                results_verdict "$results" "$what" "$verdict_log" || exit 1
                # And neither a test nor a suite in it failed. Not by the `failed` count alone: that is of tests, and a
                # fixture whose OneTimeTearDown fails (RealDataIsolation) leaves it at 0.
                python3 -I "$root/tools/test-buckets.py" judge "$results" || status=$editor_status
            fi
            if [[ $status == 0 ]]; then editmode_prove "$filter" "$results"; fi
            if (( status == 0 )); then stamp_project_files "$pre_editor_inputs"; fi
            exit "$status"
            ;;
        settings)
            [[ $# == 1 ]] || usage
            if [[ -n $remote_host ]]; then
                remote_slot_options=()
                remote_prepare settings || exit $?
                run_method PrintSettings 'settings:'
                remote_cleanup_head
                exit 0
            fi
            take_build_lock; take_unity_lock; take_light_lock
            if use_mirror; then sync_mirror; fi
            run_method PrintSettings 'settings:'
            ;;
        configure-splash)
            [[ $# == 1 ]] || usage
            if [[ -n $remote_host ]]; then
                printf 'configure-splash edits settings: it has no remote form (close the open editor first, then run it here).\n' >&2
                exit 2
            fi
            take_build_lock; take_unity_lock; take_light_lock
            if use_mirror; then
                printf 'configure-splash edits settings: close the open editor first.\n' >&2
                exit 1
            fi
            run_method ConfigureSplash 'settings:'
            ;;
        open)
            [[ $# == 1 ]] || usage
            if [[ -n $remote_host ]]; then
                printf 'open is a local interactive editor; it has no remote form (FFXU_UNITY_HOST unset opens it here).\n' >&2
                exit 2
            fi
            take_build_lock; take_unity_lock; take_light_lock
            if use_mirror; then sync_mirror; fi
            # --wait keeps the lock until the Editor process actually exits.
            editor open "$project" --batchmode --wait --args=-nographics
            ;;
        *) usage ;;
    esac
}
if [[ ${FFXU_UNITY_LIB_ONLY:-} == 1 ]]; then
    return 0 2>/dev/null || exit 0
fi
main "$@"
