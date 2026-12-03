#!/usr/bin/env bash
set -euo pipefail
root=$(cd "$(dirname "$0")/.." && pwd)
cd "$root"
export FFX_GAME_DIR="${FFX_GAME_DIR:-$(tools/find-game.sh)}"
export FFX_NO_STEAM=1 LIBGL_ALWAYS_SOFTWARE=1
mkdir -p .scratch/b5
# A single sweep owns the report and cache. Never let two sweeps overwrite one another.
exec flock -n .scratch/b5/sweep.lock python3 -I tools/sweep.py "$@"
