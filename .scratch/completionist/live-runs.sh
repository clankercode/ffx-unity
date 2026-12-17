#!/usr/bin/env bash
# B400 completionist: the live runs on x-left (brief's checks: checklist + NavMap pictures, two regions, both looks;
# cost with the window open). Run after `tools/xleft.sh sync`. A step passes only if its log carries the
# step's own PASS line and xleft exited 0; otherwise the step fails and the script exits 1 (RULES 2026-12-08).
set -u
cd "$(dirname "$(readlink -f "$0")")/../.." || exit 1
export FFXU_XLEFT_DIR=/data/shared/ffxu-runs/completionist
XL=tools/xleft.sh
SHOTS_REL=.scratch/completionist/live/shots
LOGDIR=.scratch/completionist/live
mkdir -p "$LOGDIR" "$SHOTS_REL" || exit 1

fail=0
run() { # name, required-pass-pattern, extra xleft args...
  # The in-game PASS lines live in the player log xleft pulls back for this run (printed as
  # "Log: <path>" in the wrapper output), not in the wrapper output itself. Only this step's own
  # fresh log counts: the file must exist and be newer than the step's start marker, so a log a
  # previous step left behind can never be the evidence.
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

# Checklist on the late save (airship, 108): open, unfold, cost, close. 16:9 then 21:9, remastered.
run chk-108-rem-720   "ffx selftest completionist: PASS" \
  --headless --size 1280x720 --timeout 300 -- \
  --devsave=108 --mods --assume-focus --mute --language=en --look=remastered \
  --selftest-completionist --completionist-shots="$SHOTS_REL/chk-108-rem-720" --completionist-cost=6 \
  || fail=1

run chk-108-rem-1680  "ffx selftest completionist: PASS" \
  --headless --size 1680x720 --timeout 300 -- \
  --devsave=108 --mods --assume-focus --mute --language=en --look=remastered \
  --selftest-completionist --completionist-shots="$SHOTS_REL/chk-108-rem-1680" --completionist-cost=6 \
  || fail=1

# Checklist in Classic (16:9 and 21:9).
run chk-108-cla-720   "ffx selftest completionist: PASS" \
  --headless --size 1280x720 --timeout 300 -- \
  --devsave=108 --mods --assume-focus --mute --language=en --look=classic \
  --selftest-completionist --completionist-shots="$SHOTS_REL/chk-108-cla-720" \
  || fail=1

run chk-108-cla-1680  "ffx selftest completionist: PASS" \
  --headless --size 1680x720 --timeout 300 -- \
  --devsave=108 --mods --assume-focus --mute --language=en --look=classic \
  --selftest-completionist --completionist-shots="$SHOTS_REL/chk-108-cla-1680" \
  || fail=1

# Checklist on the early save (7, Besaid): one picture each look at 16:9.
run chk-7-rem-720     "ffx selftest completionist: PASS" \
  --headless --size 1280x720 --timeout 300 -- \
  --devsave=7 --mods --assume-focus --mute --language=en --look=remastered \
  --selftest-completionist --completionist-shots="$SHOTS_REL/chk-7-rem-720" \
  || fail=1

run chk-7-cla-720     "ffx selftest completionist: PASS" \
  --headless --size 1280x720 --timeout 300 -- \
  --devsave=7 --mods --assume-focus --mute --language=en --look=classic \
  --selftest-completionist --completionist-shots="$SHOTS_REL/chk-7-cla-720" \
  || fail=1

# NavMap window, two cursor rows (different regions), both looks and sizes. The mod logs
# `nav <region> rows N: ...` per region change; the navmap self-test takes the pictures.
for sz in 1280x720 1680x720; do
  for look in remastered classic; do
    tag="nav-$look-${sz%%x*}"
    run "$tag" "navmap main ready map=382" \
      --headless --size "$sz" --timeout 300 -- \
      --devsave=108 --mods --assume-focus --mute --language=en --look="$look" \
      --selftest-airship-lang --airship-skip-orbit --airship-rows=1,6 --airship-completionist --airship-shots="$SHOTS_REL/$tag" --airship-prefix="$tag" \
      || fail=1
  done
done

echo "LIVE_DONE fail=$fail"
exit $fail
