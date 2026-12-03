# Sourced by the tools: where the machine-wide shared resources live when running from a lane
# worktree (tools/wt.sh). $root is this checkout; $shared is the main tree (the parent of the
# common .git directory), the same as $root in the main tree itself.
#   $shared/.scratch/unity.lock    one Unity job at a time on the machine
#   $shared/.scratch/refs          the reference oracle's pictures
#   $shared/.build/cargo-target    the Cargo build directory (Cargo locks it itself)
# Each checkout keeps its own .scratch (logs, the Unity mirror and its Library) and .build/player.
shared=$(cd -- "$(git -C "$root" rev-parse --path-format=absolute --git-common-dir)/.." && pwd)
