#!/usr/bin/env bash
# run.sh NAME FILTER: compile, then the filtered EditMode tests; each step fails by itself.
name=$1; filter=$2; out=.scratch/mod-ui-repairs
guards='QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests'
tools/unity.sh check > $out/check-$name.log 2>&1 || { echo "CHECK FAIL"; grep 'error CS' $out/check-$name.log | sort -u | head -20; exit 1; }
grep 'compile ok' $out/check-$name.log || { echo "NO COMPILE LINE"; exit 1; }
touch $out/.before
tools/unity.sh test EditMode "$filter|$guards" > $out/test-$name.log 2>&1; code=$?
xml=$(find .scratch -maxdepth 1 -name 'unity-EditMode.*.xml' -newer $out/.before | head -1)
[ -n "$xml" ] || { echo "NO RESULT FILE (exit $code)"; tail -5 $out/test-$name.log; exit 1; }
echo "test exit $code"; python3 -I $out/totals.py "$xml"
exit $code
