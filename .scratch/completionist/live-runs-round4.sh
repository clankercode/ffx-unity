#!/usr/bin/env bash
# B400 completionist round 4 (lead): after the ffxu-dev merge + API 49, one live checklist + one
# nav run at 1280x720 on the merged player. Same protocol as live-runs.sh: a step passes only if
# xleft exited 0 and its own fresh pulled log carries the step's PASS line; else the script exits 1.
set -u
cd "$(dirname "$(readlink -f "$0")")/../.." || exit 1
export FFXU_XLEFT_DIR=/data/shared/ffxu-runs/completionist
XL=tools/xleft.sh
SHOTS_REL=.scratch/completionist/live/shots
LOGDIR=.scratch/completionist/live
mkdir -p "$LOGDIR" "$SHOTS_REL" || exit 1

fail=0
run() {
  local name=$1 pat=$2; shift 2
  echo "== $name =="
  local marker="$LOGDIR/$name.started"
  : > "$marker"
  "$XL" run "$@" > "$LOGDIR/$name.log" 2>&1
  local rc=$?
  local plog line=""
  plog=$(sed -n 's/^Log: //p' "$LOGDIR/$name.log" | head -1)
  if [[ -n $plog && -f $plog && $plog -nt $marker ]]; then
    line=$(grep -m1 "$pat" "$plog")
  fi
  if [[ $rc -ne 0 || -z $line ]]; then
    echo "$name EXIT=$rc STEP FAIL (missing '$pat')"
    tail -3 "$LOGDIR/$name.log"
    fail=1
    return 1
  fi
  echo "$name EXIT=$rc PASS: $line"
  return 0
}

run r4-chk-108-rem-720 "ffx selftest completionist: PASS" \
  --headless --size 1280x720 --timeout 300 -- \
  --devsave=108 --mods --assume-focus --mute --language=en --look=remastered \
  --selftest-completionist --completionist-shots="$SHOTS_REL/r4-chk-108-rem-720" \
  || fail=1

run r4-nav-rem-1280 "navmap main ready map=382" \
  --headless --size 1280x720 --timeout 300 -- \
  --devsave=108 --mods --assume-focus --mute --language=en --look=remastered \
  --selftest-airship-lang --airship-skip-orbit --airship-rows=1,6 --airship-completionist --airship-shots="$SHOTS_REL/r4-nav-rem-1280" --airship-prefix=r4-nav \
  || fail=1

echo "LIVE_DONE fail=$fail"
exit $fail
