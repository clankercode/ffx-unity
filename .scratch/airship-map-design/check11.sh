#!/usr/bin/env bash
# The stepped self-test's "selected" still now waits for the pick's hop and the screen to rest, then checks every label
# (the ship's tag too) before the picture. Compile, the lane's filter, a build, then the stepped stills (ui8) on x-left.
set -uo pipefail
cd /data/projects/ffx-unity-wt/airship-map-design
F='AirshipUi|AirshipMap|AirshipLook|NavMap|WorldMap|SettingsChoiceGroups|OptionsPanel|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|FrameClipTests'
S=.scratch/airship-map-design
free -g | sed -n 2p
python3 -I tools/check-test-filter.py "$F" || { echo "FILTER STEP FAIL"; exit 1; }
tools/unity.sh check || { echo "CHECK STEP FAIL"; exit 1; }
tools/unity.sh test EditMode "$F" || { echo "TEST STEP FAIL"; exit 1; }
echo "CHECKS OK"
tools/unity.sh build linux64 > "$S/build11.log" 2>&1 || { echo "BUILD STEP FAIL"; tail -20 "$S/build11.log"; exit 1; }
echo "BUILD OK"
"$S/run-ui.sh" ui8 || { echo "UI STEP FAIL"; exit 1; }
grep -q "ffx selftest airship-ui PASS" "$S/runs/ui8/selftest-1920x1080.txt" || { echo "UI 1080 STEP FAIL"; exit 1; }
grep -q "ffx selftest airship-ui PASS" "$S/runs/ui8/selftest-2560x1440.txt" || { echo "UI 1440 STEP FAIL"; exit 1; }
echo "ALL OK"
