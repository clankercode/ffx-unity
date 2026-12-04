# Sourced by the tools: where the machine-wide shared resources live when running from a lane
# worktree (tools/wt.sh). $root is this checkout; $shared is the main tree (the parent of the
# common .git directory), the same as $root in the main tree itself.
#   $shared/.scratch/build.lock    one heavy FFXU build (cargo or Unity) at a time on the machine
#   $shared/.scratch/unity.lock    one Unity job at a time on the machine
#   $shared/.scratch/refs          the reference oracle's pictures
#   $shared/.build/cargo-target    the Cargo build directory (Cargo locks it itself)
#   $shared/.build/ffx-rust-patched patched copies of pinned upstream/ffx-rust (tools/ffx-rust-source.sh)
# Each checkout keeps its own .scratch (logs, the Unity mirror and its Library) and .build/player.
shared=$(cd -- "$(git -C "$root" rev-parse --path-format=absolute --git-common-dir)/.." && pwd)

# Take the machine-wide build lock on fd 8 for the rest of the calling script (2026-12-04: other
# projects' live tests stop when the machine's load passes 30; a Unity build plus cargo took it to 44).
# Take it before unity.lock, never after. A script run by one that holds it inherits the lock
# (FFXU_BUILD_LOCKED), so nested tools never wait on themselves.
take_build_lock() {
    [[ -n ${FFXU_BUILD_LOCKED:-} ]] && return 0
    mkdir -p "$shared/.scratch"
    exec 8>"$shared/.scratch/build.lock"
    if ! flock --exclusive --nonblock 8; then
        printf 'Waiting for another FFXU build (%s/.scratch/build.lock)...\n' "$shared" >&2
        flock --exclusive 8
    fi
    export FFXU_BUILD_LOCKED=1
}
