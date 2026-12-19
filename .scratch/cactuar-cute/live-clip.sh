#!/usr/bin/env bash
# B560: hidden run (x-left by default, HOST=x-boss to override) of the autosave clip in bika02 (devsave 82), then fetch the frames and encode a 60 fps mp4.
# Usage: live-clip.sh LOOK(classic|remastered) N
set -uo pipefail
cd -- "$(dirname -- "$(readlink -f -- "${BASH_SOURCE[0]}")")/../.." || { echo "CD FAIL"; exit 1; }
export FFXU_XLEFT_DIR=/data/shared/ffxu-runs/cactuar-cute
look=${1:-classic} n=${2:-1}
out=.scratch/cactuar-cute/clip
log=.scratch/cactuar-cute/logs/live-$look-$n.log
mkdir -p "$out"
tag=cute-$look
look_arg=()
[[ $look == classic ]] && look_arg=(--look=classic)
tools/xleft.sh --host "${HOST:-x-left}" run --headless --fresh --timeout 150 --size 1920x1080 -- \
    --selftest-autosave-chocobo=clip --devsave=82 --autosave-warp=137,0 --autosave-shots=clip --autosave-tag=$tag \
    "${look_arg[@]}" --mute > "$log" 2>&1 || { echo "RUN FAIL $look $n (exit $?)"; tail -20 "$log"; exit 1; }
stamp=$(cat .scratch/xleft/latest.stamp)
grep -E "clip ok|PASS|FAIL" "$log" | tail -3
tools/xleft.sh --host "${HOST:-x-left}" fetch "$stamp/data/clip/$tag" || { echo "FETCH FAIL"; exit 1; }
rm -rf "$out/$tag"; mv ".scratch/xleft/$tag" "$out/$tag" || { echo "MOVE FAIL"; exit 1; }
echo "stamp=$stamp frames=$(ls "$out/$tag"/*.jpg 2>/dev/null | wc -l)"
head -2 "$out/$tag/frames.csv"
