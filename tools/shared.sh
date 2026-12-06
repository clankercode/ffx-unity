# shellcheck shell=bash
# Sourced by the tools: where the machine-wide shared resources live when running from a lane
# worktree (tools/wt.sh). $root is this checkout; $shared is the main tree (the parent of the
# common .git directory), the same as $root in the main tree itself.
#   $shared/.scratch/build.lock.N  heavy FFXU builds (cargo or Unity); N slots, FFXU_BUILD_SLOTS (default 2: three Unity editors at once left local-box ~5 GB free, 2026-12-06)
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
# How many heavy builds at once. One number: build slots and Unity slots both use it.
FFXU_BUILD_SLOTS=${FFXU_BUILD_SLOTS:-2}

# Try each slot file once. On success, $2 (a variable name) is the open fd holding the lock.
_slot_try() {
    local prefix=$1 varname=$2 n i fd
    n=${FFXU_BUILD_SLOTS:-2}
    [[ $n =~ ^[0-9]+$ && $n -ge 1 ]] || n=1
    for ((i=1; i<=n; i++)); do
        exec {fd}>"$shared/.scratch/${prefix}.${i}"
        if flock --exclusive --nonblock "$fd"; then
            printf -v "$varname" '%s' "$fd"
            return 0
        fi
        eval "exec ${fd}>&-"
    done
    return 1
}

take_build_lock() {
    [[ -n ${FFXU_BUILD_LOCKED:-} ]] && return 0
    local next=$shared/.scratch/build.lock.next said=0 next_pid="" priority=0
    [[ ${1:-} == --priority ]] && priority=1
    mkdir -p "$shared/.scratch"
    if (( priority )); then
        build_lock_me > "$next"
    fi
    while :; do
        if (( ! priority )) && build_lock_next_alive; then
            (( said++ == 0 )) && printf 'Waiting: a progress build (PID %s) goes first (%s)...\n' "$next_pid" "$next" >&2
            sleep 2; continue
        fi
        _slot_try build.lock FFXU_BUILD_LOCK_FD && break
        if (( priority )); then
            (( said++ == 0 )) && printf 'Waiting for a free FFXU build slot; this release goes next (%s, %s slots)...\n' "$next" "$FFXU_BUILD_SLOTS" >&2
        else
            (( said++ == 0 )) && printf 'Waiting for another FFXU build (%s/.scratch/build.lock.*, %s slots)...\n' "$shared" "$FFXU_BUILD_SLOTS" >&2
        fi
        sleep 2
    done
    (( priority )) && build_lock_next_clear
    export FFXU_BUILD_LOCKED=1
}

# One Unity editor in this checkout (its mirror), and one machine-wide Unity slot.
# Call after take_build_lock. The fd stays open for the rest of the script.
take_unity_lock() {
    [[ -n ${FFXU_UNITY_LOCKED:-} ]] && return 0
    local said=0
    mkdir -p "$root/.scratch" "$shared/.scratch"
    exec 9>"$root/.scratch/unity.lock"
    if ! flock --exclusive --nonblock 9; then
        printf 'Waiting for the other Unity job in this checkout (%s/.scratch/unity.lock)...\n' "$root" >&2
        flock --exclusive 9
    fi
    while ! _slot_try unity.lock FFXU_UNITY_LOCK_FD; do
        (( said++ == 0 )) && printf 'Waiting for a Unity slot (%s/.scratch/unity.lock.*, %s slots)...\n' "$shared" "$FFXU_BUILD_SLOTS" >&2
        sleep 2
    done
    export FFXU_UNITY_LOCKED=1
}
# Give the build lock back before the calling script ends (a release before its smoke checks).
drop_build_lock() {
    [[ ${FFXU_BUILD_LOCKED:-} == 1 ]] || return 0
    if [[ -n ${FFXU_BUILD_LOCK_FD:-} ]]; then
        flock --unlock "$FFXU_BUILD_LOCK_FD" 2>/dev/null || true
        eval "exec ${FFXU_BUILD_LOCK_FD}>&-"
    fi
    unset FFXU_BUILD_LOCKED FFXU_BUILD_LOCK_FD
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
