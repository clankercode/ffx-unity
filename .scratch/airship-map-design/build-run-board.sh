#!/usr/bin/env bash
# Build the player, then run the live board self-test (our screen on the board seam) on x-left, hidden, per take.
# usage: build-run-board.sh TAG [TAKE...]   (takes default glass); NOBUILD=1 skips the build
set -uo pipefail
cd /data/projects/ffx-unity-wt/airship-map-design
export FFXU_XLEFT_DIR=/data/shared/ffxu-runs/airship-map-design
tag=${1:?tag}; shift
takes=("$@"); [[ ${#takes[@]} -gt 0 ]] || takes=(glass)
out=.scratch/airship-map-design/runs/$tag
mkdir -p "$out"
if [[ -z "${NOBUILD:-}" ]]; then
    tools/unity.sh build linux64 > "$out/build.log" 2>&1 || { echo "BUILD STEP FAIL"; tail -20 "$out/build.log"; exit 1; }
    echo "BUILD OK"
fi
host=${UI_HOST:-x-left}
size=${UI_SIZE:-1920x1080}
tools/xleft.sh --host "$host" sync > "$out/sync.log" 2>&1 || { echo "SYNC STEP FAIL"; tail -5 "$out/sync.log"; exit 1; }
fails=0
for take in "${takes[@]}"; do
    tools/xleft.sh --host "$host" run --headless --fresh --timeout ${UI_TIMEOUT:-290} --size "$size" -- --mute --devsave=108 \
        --assume-focus --airship-map-board --airship-ui="$take" --selftest-airship-ui-board --airship-ui-shots=shots \
        ${UI_ARGS:-} > "$out/run-$take.log" 2>&1
    rc=$?
    stamp=$(cat .scratch/xleft/latest.stamp)
    echo "$take stamp $stamp rc $rc"
    cp ".scratch/xleft/$stamp.log" "$out/player-$take.log"
    grep -h "ffx selftest airship-ui-board\|ffx airship-map\|ffx board" "$out/player-$take.log" > "$out/selftest-$take.txt"
    grep -E "PASS|FAIL" "$out/selftest-$take.txt" | tail -3
    grep -q "ffx selftest airship-ui-board PASS" "$out/selftest-$take.txt" || fails=$((fails+1))
    tools/xleft.sh --host "$host" fetch "$stamp/data/shots" > /dev/null 2>&1 || { echo "FETCH FAIL $take"; continue; }
    rm -rf "$out/shots-$take"; mv .scratch/xleft/shots "$out/shots-$take"
done
[[ $fails -eq 0 ]] || { echo "SELFTEST STEP FAIL ($fails)"; exit 1; }
echo DONE
