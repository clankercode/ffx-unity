#!/usr/bin/env bash
# B578 post-merge pictures: build bd0a80163+ on x-left, sync, one Moonflow room (genk01) and one Macalania forest
# room (mcfr00, devsave 54 as B549 used). Each step fails alone.
set -uo pipefail
cd /data/projects/ffx-unity-wt/moonflow-flora || exit 2
export FFXU_UNITY_HOST=x-left FFXU_XLEFT_DIR=/data/shared/ffxu-runs/moonflow-flora
T=.scratch/moonflow-flora/tools L=.scratch/moonflow-flora/logs R=.scratch/moonflow-flora/runs
echo "== chain10 start $(date -u +%H:%MZ) at $(git rev-parse --short HEAD)"
tools/unity.sh build linux64 > $L/build-r6.log 2>&1 || { echo "BUILD STEP FAIL"; exit 1; }
echo "BUILD ok"
tools/xleft.sh --host x-left sync > $L/sync-r6.log 2>&1 || { echo "SYNC STEP FAIL"; exit 1; }
echo "SYNC ok"
common=(--look=remastered --mute --selftest-foliage=shots --foliage-no-views)
rm -rf $R/merge-genk01 $R/merge-mcfr00
$T/run.sh x-left merge-genk01 240 -- --devsave=47 "${common[@]}" --foliage-jump=105 > /dev/null 2>&1; echo "RUN genk01 rc $?"
$T/run.sh x-left merge-mcfr00 240 -- --devsave=54 "${common[@]}" --foliage-jump=110 > /dev/null 2>&1; echo "RUN mcfr00 rc $?"
for r in merge-genk01 merge-mcfr00; do
  echo "== $r: $(ls $R/$r/shots 2>/dev/null | wc -l) shots"
  grep -E "moonflow native|flora forest:" $R/$r/player.log | cut -c1-200 | head -4
done
echo "CHAIN10 DONE"
