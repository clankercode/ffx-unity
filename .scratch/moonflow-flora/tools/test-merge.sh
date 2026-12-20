#!/usr/bin/env bash
# B578: compile + filtered EditMode on the ffxu-dev merge, locally (x-boss), so x-left stays quiet for the solo census.
set -uo pipefail
cd /data/projects/ffx-unity-wt/moonflow-flora || exit 2
unset FFXU_UNITY_HOST
L=.scratch/moonflow-flora/logs
echo "start $(date -u +%H:%MZ) load $(cut -d' ' -f1 /proc/loadavg) at $(git rev-parse --short HEAD)"
nice -n 10 tools/unity.sh check > $L/check-r6.log 2>&1 || { echo "CHECK STEP FAIL"; exit 1; }
echo "CHECK ok $(grep -i 'compile' $L/check-r6.log | tail -1 | cut -c1-100)"
nice -n 10 tools/unity.sh test EditMode "FloraMoonflowTests|FloraRegionTests|FoliageSideWorkTests|FoliageRules|Foliage|Flora|FloraForest|ShadowRule" > $L/test-r6.log 2>&1
rc=$?; x=$(grep -o 'EditMode results: [^ ]*' $L/test-r6.log | tail -1 | cut -d' ' -f3)
sum=$(grep -o '<test-run [^>]*' "$x" 2>/dev/null | grep -o '\(total\|passed\|failed\|skipped\)="[0-9]*"' | tr '\n' ' ')
echo "TEST rc $rc $sum ($x)"
