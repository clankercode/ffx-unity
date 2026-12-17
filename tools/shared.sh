# shellcheck shell=bash
# Sourced by the tools: where the machine-wide shared resources live when running from a lane
# worktree (tools/wt.sh). $root is this checkout; $shared is the main tree (the parent of the
# common .git directory), the same as $root in the main tree itself.
#   $shared/.scratch/build.lock.N  heavy FFXU builds (cargo or Unity); N slots, FFXU_BUILD_SLOTS (default 3: the owner, 2026-12-06 18:17;
#     each heavy step still waits for free memory, and the slice caps them all at 8 cores and 18 GB)
#   $shared/.scratch/unity.lock.N  Unity editor jobs; the same slot count
#   $root/.scratch/unity.lock      one Unity editor per checkout (that checkout's mirror)
#   $shared/.scratch/refs          the reference oracle's pictures
#   $shared/.build/cargo-target    the Cargo build directory (Cargo locks it itself)
#   $shared/.build/ffx-rust-patched patched copies of pinned upstream/ffx-rust (tools/ffx-rust-source.sh)
# Each checkout keeps its own .scratch (logs, the Unity mirror and its Library) and .build/player.
# shellcheck disable=SC2154 # $root is the sourcing script's checkout
shared=$(cd -- "$(git -C "$root" rev-parse --path-format=absolute --git-common-dir)/.." && pwd)

# Take one machine-wide build slot for the rest of the calling script (2026-12-04: other projects'
# live tests stop when the machine's load passes 30; a Unity build plus cargo, before the 2-worker
# cap, took it to 44). The slice still caps every FFXU job together at 8 cores and 18 GB, so the
# slot count is 3 (owner, 2026-12-06: 2-4 is fine; 4 presses the 18 GB cap). Override with
# FFXU_BUILD_SLOTS. Take a build slot before a Unity slot, never after. A script run by one that
# holds it inherits the lock (FFXU_BUILD_LOCKED), so nested tools never wait on themselves.
# A progress build goes first (take_build_lock --priority, tools/release.sh): while it waits, its PID is in
# build.lock.next, and other takers hold back until it has the lock, so it takes the lock next when the running job
# ends. A running job is never interrupted. (Checkouts that haven't merged this queue in the kernel as before.)
# The entry is "PID START" (START: the process's start time in /proc/PID/stat), so a PID that a dead release left
# behind and the kernel gave to another process blocks nobody.
build_lock_me() { printf '%s %s\n' "$$" "$(cut -d' ' -f22 "/proc/$$/stat" 2>/dev/null)"; }
# 0 when build.lock.next names a live process other than this shell; its PID in $next_pid
build_lock_next_alive() {
    local pid start
    { read -r pid start < "$shared/.scratch/build.lock.next"; } 2>/dev/null || return 1
    next_pid=$pid
    [[ $pid =~ ^[0-9]+$ && $pid != "$$" ]] || return 1
    [[ $(cut -d' ' -f22 "/proc/$pid/stat" 2>/dev/null) == "${start:-?}" ]]
}
# drop this shell's place in line (a release that got the lock, or ends early: its EXIT trap)
build_lock_next_clear() { [[ $(cat "$shared/.scratch/build.lock.next" 2>/dev/null) == "$(build_lock_me)" ]] && rm -f -- "$shared/.scratch/build.lock.next"; return 0; }
# Small jobs (filtered tests) get a turn before ordinary build slots: each small waiter leaves a live ticket and
# ordinary takers hold back while one exists. The slot count and the memory cap do not change: at most the same two
# editors run, but a quick test need not sit behind a chain of player builds. The progress build's --priority is
# still above this queue.
build_lock_small_add() {
    local dir="$shared/.scratch/build-small-next" tmp
    mkdir -p -- "$dir"
    tmp=$dir/.$$.tmp
    build_lock_me > "$tmp" && mv -f -- "$tmp" "$dir/$$" || rm -f -- "$tmp"
}
build_lock_small_clear() {
    local f
    for f in "$shared/.scratch/build-small-next/"*; do
        [[ -f $f ]] || continue
        [[ $(cat "$f" 2>/dev/null) == "$(build_lock_me)" ]] && rm -f -- "$f"
    done
    return 0
}
# true when a live small-job ticket belongs to another process; stale tickets (a killed lane) are removed.
build_lock_small_alive() {
    local f pid start
    for f in "$shared/.scratch/build-small-next/"*; do
        [[ -f $f ]] || continue
        { read -r pid start < "$f"; } 2>/dev/null || { rm -f -- "$f"; continue; }
        if _lock_pid_alive "$pid" "$start" && [[ $pid != "$$" ]]; then return 0; fi
        [[ $pid == "$$" ]] || rm -f -- "$f"
    done
    return 1
}
# How many heavy builds at once. One number: build slots and Unity slots both use it.
FFXU_BUILD_SLOTS=${FFXU_BUILD_SLOTS:-3}
# One machine-wide history of slot waits and holds. FFXU_BUILD_LOCK_LOG moves it for tests.
FFXU_BUILD_LOCK_LOG=${FFXU_BUILD_LOCK_LOG:-$shared/.scratch/build-lock.log}

# Who is waiting or holding. The command is one line and never includes Unity's access token.
_lock_command() {
    local text
    if [[ -n ${FFXU_LOCK_COMMAND:-} ]]; then
        text=$FFXU_LOCK_COMMAND
    else
        text=$(printf '%q ' "$0" "$@")
        text=${text% }
    fi
    text=$(printf '%s' "$text" | sed -E 's/(-accessToken|-hubSessionId)(=| )[^ ]+/\1\2[redacted]/g')
    printf '%s' "${text:0:300}"
}
_lock_log() {
    local event=$1 label=$2 slot=${3:--} waited=${4:--} held=${5:--} command=${6:--}
    mkdir -p -- "$(dirname -- "$FFXU_BUILD_LOCK_LOG")" 2>/dev/null || true
    printf '%s\t%s\t%s\tpid=%s\tworktree=%s\tslot=%s\twait=%ss\theld=%ss\tcommand=%s\n' \
        "$(date -Is)" "$event" "$label" "$$" "$(basename -- "$root")" "$slot" "$waited" "$held" "$command" \
        >> "$FFXU_BUILD_LOCK_LOG" 2>/dev/null || true
}
_lock_pid_alive() { [[ ${1:-} =~ ^[0-9]+$ && $(cut -d' ' -f22 "/proc/$1/stat" 2>/dev/null) == "${2:-?}" ]]; }
_lock_write_owner() {
    local prefix=$1 slot=$2 start=$3 acquired=$4 command=$5 owner tmp
    owner=$shared/.scratch/${prefix}.${slot}.owner
    tmp=$owner.$$
    {
        printf '%s\n' "$$"
        printf '%s\n' "$start"
        printf '%s\n' "$acquired"
        printf '%s\n' "$root"
        printf '%s\n' "$command"
    } > "$tmp" 2>/dev/null && mv -f -- "$tmp" "$owner" 2>/dev/null || rm -f -- "$tmp" 2>/dev/null || true
}
_lock_drop_owner() {
    local prefix=$1 slot=$2 pid
    [[ -n ${slot:-} ]] || return 0
    read -r pid < "$shared/.scratch/${prefix}.${slot}.owner" 2>/dev/null || return 0
    [[ $pid == "$$" ]] && rm -f -- "$shared/.scratch/${prefix}.${slot}.owner"
}
# The holders of the slot files, for a waiting lane. Owner files carry the worktree and command; lslocks
# covers jobs started before this logging existed. One process can hold a lock through several inherited fds:
# list each PID once.
print_lock_holders() {
    local prefix=$1 now pid start acquired worktree command owner slot path seen=" " i
    now=$(date +%s)
    for ((i=1; i<=FFXU_BUILD_SLOTS; i++)); do
        owner=$shared/.scratch/${prefix}.${i}.owner
        [[ -f $owner ]] || continue
        {
            read -r pid; read -r start; read -r acquired; read -r worktree; read -r command
        } < "$owner" || true
        _lock_pid_alive "$pid" "$start" || continue
        printf '  %s: %s, %ss (PID %s)\n' "${worktree:-?}" "${command:-?}" "$(( now - ${acquired:-now} ))" "$pid" >&2
        seen+="$pid "
    done
    command -v lslocks >/dev/null 2>&1 || return 0
    while read -r pid path; do
        [[ $pid =~ ^[0-9]+$ && $path == "$shared/.scratch/${prefix}".* ]] || continue
        slot=${path##*.}
        [[ $slot =~ ^[0-9]+$ && $slot -le $FFXU_BUILD_SLOTS ]] || continue
        [[ $seen == *" $pid "* ]] && continue
        owner=$shared/.scratch/${prefix}.${slot}.owner
        [[ -f $owner ]] && continue
        worktree=$(readlink -- "/proc/$pid/cwd" 2>/dev/null || printf '?')
        # 2>/dev/null before the < (bash applies redirects left to right, so a vanished
        # holder's missing cmdline would otherwise print and, under set -e, kill the waiter).
        command=$( { tr '\0' ' ' 2>/dev/null < "/proc/$pid/cmdline" || true; } | sed -E 's/(-accessToken|-hubSessionId)(=| )[^ ]+/\1\2[redacted]/g')
        command=${command:-?}
        command=${command//$'\n'/ }
        command=${command//$'\t'/ }
        printf '  %s: %s (PID %s, holder from before lock logging)\n' "${worktree:-?}" "${command:0:300}" "$pid" >&2
        seen+="$pid "
    done < <(lslocks -n -o PID,PATH 2>/dev/null)
    return 0
}
_wait_report() {
    local label=$1 waited=$2
    printf '  %s slot wait: %ss; current holders:\n' "$label" "$waited" >&2
    print_lock_holders "$label"
}

# Try each slot file once. On success, $2 (a variable name) is the open fd holding the lock. The slot index is
# left in _slot_last_index for the caller's owner record.
_slot_try() {
    local prefix=$1 varname=$2 n i fd
    n=${FFXU_BUILD_SLOTS:-3}
    [[ $n =~ ^[0-9]+$ && $n -ge 1 ]] || n=1
    for ((i=1; i<=n; i++)); do
        exec {fd}>"$shared/.scratch/${prefix}.${i}"
        if flock --exclusive --nonblock "$fd"; then
            printf -v "$varname" '%s' "$fd"
            _slot_last_index=$i
            return 0
        fi
        eval "exec ${fd}>&-"
    done
    return 1
}
# At a script's exit, give back both slot kinds and the priority place. Each release is idempotent.
build_lock_exit() {
    trap - EXIT
    build_lock_next_clear 2>/dev/null || true
    build_lock_small_clear 2>/dev/null || true
    drop_unity_lock 2>/dev/null || true
    drop_build_lock 2>/dev/null || true
}
_lock_exit_trap() {
    [[ -n $(trap -p EXIT) ]] || trap build_lock_exit EXIT
}

take_build_lock() {
    [[ -n ${FFXU_BUILD_LOCKED:-} ]] && return 0
    local next=$shared/.scratch/build.lock.next said=0 next_pid="" priority=0 small=0 waited=0 command
    case ${1:-} in
        --priority) priority=1 ;;
        --small) small=1 ;;
    esac
    mkdir -p "$shared/.scratch"
    _lock_exit_trap
    command=$(_lock_command "$@")
    FFXU_BUILD_HELD_COMMAND=$command
    _lock_log queued build.lock - - - "$command"
    if (( small )); then build_lock_small_add; fi
    if (( priority )); then
        build_lock_me > "$next"
    fi
    while :; do
        if (( ! priority )) && build_lock_next_alive; then
            if (( said == 0 || said % 15 == 0 )); then
                printf 'Waiting: a progress build (PID %s) goes first (%s)...\n' "$next_pid" "$next" >&2
                _wait_report build.lock "$waited"
            fi
            (( said++ )) || true
            sleep 2; waited=$((waited + 2)); continue
        fi
        if (( ! priority && ! small )) && build_lock_small_alive; then
            if (( said == 0 || said % 15 == 0 )); then
                printf 'Waiting: a small filtered test goes first (small-job tickets in %s/.scratch/build-small-next)...\n' "$shared" >&2
                _wait_report build.lock "$waited"
            fi
            (( said++ )) || true
            sleep 2; waited=$((waited + 2)); continue
        fi
        _slot_try build.lock FFXU_BUILD_LOCK_FD && break
        if (( said == 0 || said % 15 == 0 )); then
            if (( priority )); then
                printf 'Waiting for a free FFXU build slot; this release goes next (%s, %s slots)...\n' "$next" "$FFXU_BUILD_SLOTS" >&2
            elif (( small )); then
                printf 'Waiting for a free FFXU build slot for a filtered test (%s, %s slots)...\n' "$shared" "$FFXU_BUILD_SLOTS" >&2
            else
                printf 'Waiting for another FFXU build (%s/.scratch/build.lock.*, %s slots)...\n' "$shared" "$FFXU_BUILD_SLOTS" >&2
            fi
            _wait_report build.lock "$waited"
        fi
        (( said++ )) || true
        sleep 2; waited=$((waited + 2))
    done
    if (( small )); then build_lock_small_clear; fi
    (( priority )) && build_lock_next_clear
    FFXU_BUILD_HELD_SLOT=$_slot_last_index
    FFXU_BUILD_HELD_AT=$SECONDS
    FFXU_BUILD_HELD_EPOCH=$(date +%s)
    FFXU_BUILD_HELD_START=$(cut -d' ' -f22 "/proc/$$/stat" 2>/dev/null)
    _lock_write_owner build.lock "$FFXU_BUILD_HELD_SLOT" "$FFXU_BUILD_HELD_START" "$FFXU_BUILD_HELD_EPOCH" "$command"
    _lock_log acquired build.lock "$FFXU_BUILD_HELD_SLOT" "$waited" - "$command"
    export FFXU_BUILD_LOCKED=1
}

# One Unity editor in this checkout (its mirror), and one machine-wide Unity slot.
# Call after take_build_lock. The fd stays open for the rest of the script.
take_unity_lock() {
    [[ -n ${FFXU_UNITY_LOCKED:-} ]] && return 0
    local said=0 waited=0 command
    mkdir -p "$root/.scratch" "$shared/.scratch"
    _lock_exit_trap
    command=$(_lock_command "$@")
    FFXU_UNITY_HELD_COMMAND=$command
    exec 9>"$root/.scratch/unity.lock"
    if ! flock --exclusive --nonblock 9; then
        printf 'Waiting for the other Unity job in this checkout (%s/.scratch/unity.lock)...\n' "$root" >&2
        flock --exclusive 9
    fi
    _lock_log queued unity.lock - - - "$command"
    while ! _slot_try unity.lock FFXU_UNITY_LOCK_FD; do
        if (( said == 0 || said % 15 == 0 )); then
            printf 'Waiting for a Unity slot (%s/.scratch/unity.lock.*, %s slots)...\n' "$shared" "$FFXU_BUILD_SLOTS" >&2
            _wait_report unity.lock "$waited"
        fi
        (( said++ )) || true
        sleep 2; waited=$((waited + 2))
    done
    FFXU_UNITY_HELD_SLOT=$_slot_last_index
    FFXU_UNITY_HELD_AT=$SECONDS
    FFXU_UNITY_HELD_EPOCH=$(date +%s)
    FFXU_UNITY_HELD_START=$(cut -d' ' -f22 "/proc/$$/stat" 2>/dev/null)
    _lock_write_owner unity.lock "$FFXU_UNITY_HELD_SLOT" "$FFXU_UNITY_HELD_START" "$FFXU_UNITY_HELD_EPOCH" "$command"
    _lock_log acquired unity.lock "$FFXU_UNITY_HELD_SLOT" "$waited" - "$command"
    export FFXU_UNITY_LOCKED=1
}
# Give a slot back before the calling script ends (a release does this for its build lock before its smoke checks).
drop_build_lock() {
    [[ ${FFXU_BUILD_LOCKED:-} == 1 ]] || return 0
    local held
    _lock_drop_owner build.lock "${FFXU_BUILD_HELD_SLOT:-}"
    held=$(( SECONDS - ${FFXU_BUILD_HELD_AT:-$SECONDS} ))
    (( held >= 0 )) || held=0
    _lock_log released build.lock "${FFXU_BUILD_HELD_SLOT:--}" - "$held" "${FFXU_BUILD_HELD_COMMAND:--}"
    if [[ -n ${FFXU_BUILD_LOCK_FD:-} ]]; then
        flock --unlock "$FFXU_BUILD_LOCK_FD" 2>/dev/null || true
        eval "exec ${FFXU_BUILD_LOCK_FD}>&-"
    fi
    unset FFXU_BUILD_LOCKED FFXU_BUILD_LOCK_FD FFXU_BUILD_HELD_SLOT FFXU_BUILD_HELD_AT FFXU_BUILD_HELD_EPOCH FFXU_BUILD_HELD_START FFXU_BUILD_HELD_COMMAND
}
drop_unity_lock() {
    [[ ${FFXU_UNITY_LOCKED:-} == 1 ]] || return 0
    local held
    _lock_drop_owner unity.lock "${FFXU_UNITY_HELD_SLOT:-}"
    held=$(( SECONDS - ${FFXU_UNITY_HELD_AT:-$SECONDS} ))
    (( held >= 0 )) || held=0
    _lock_log released unity.lock "${FFXU_UNITY_HELD_SLOT:--}" - "$held" "${FFXU_UNITY_HELD_COMMAND:--}"
    if [[ -n ${FFXU_UNITY_LOCK_FD:-} ]]; then
        flock --unlock "$FFXU_UNITY_LOCK_FD" 2>/dev/null || true
        eval "exec ${FFXU_UNITY_LOCK_FD}>&-"
    fi
    unset FFXU_UNITY_LOCKED FFXU_UNITY_LOCK_FD FFXU_UNITY_HELD_SLOT FFXU_UNITY_HELD_AT FFXU_UNITY_HELD_EPOCH FFXU_UNITY_HELD_START FFXU_UNITY_HELD_COMMAND
}

# Proven results that a progress build may reuse (tools/release.sh), keyed by content, not by commit: a later commit
# that changed none of a step's inputs has the same key. The stamps are the main tree's, shared by every checkout.
#   $shared/.scratch/proven/editmode-KEY   EditMode passed (tools/unity.sh test) on these sources and this plug-in
#   $shared/.scratch/proven/native-KEY     native build, clippy and tests passed (tools/release.sh) on these sources
# shellcheck disable=SC2034 # used by the sourcing scripts
proven=$shared/.scratch/proven
linux_plugin=$root/unity/FFXUnity/Assets/FFXU/Plugins/Linux/x86_64/libffx_unity_core.so
plugin_sha() { sha256sum -- "$linux_plugin" 2>/dev/null | cut -c1-16 || echo none; }
# The EditMode tests' inputs at HEAD: the Unity project's tree and the installed Linux plug-in (some tests call it).
editmode_key() { printf '%s-%s\n' "$(git -C "$root" rev-parse HEAD:unity/FFXUnity | cut -c1-16)" "$(plugin_sha)"; }
# The native build's inputs at HEAD (or the commit given): our crates, the carried patches, the pinned ffx-rust and the tools that build it.
native_key() {
    local p out="" rev=${1:-HEAD}
    for p in native docs/upstream upstream/ffx-rust tools/native.sh tools/ffx-rust-source.sh; do
        out+=$(git -C "$root" rev-parse "$rev:$p" 2>/dev/null) || return 1
    done
    printf '%s\n' "$out" | sha256sum | cut -c1-16
}
