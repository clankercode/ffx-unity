#!/usr/bin/env bash
# Review of lane/test-hold-resets: each step fails on its own (never a set -e chain that hides which step broke).
root=/data/projects/ffx-unity-wt/test-hold-resets
out="$root/.scratch/test-hold-resets"
cd "$root" || { echo "STEP CD FAIL"; exit 1; }
mkdir -p "$out"
counts() {  # the <test-run ...> line's counts of the results file the log names
    local xml
    xml=$(sed -n 's/^EditMode results: //p' "$1" | tail -n 1)
    [[ -n $xml && -f $xml ]] || { echo "no results file named in $1"; return 1; }
    grep -o '<test-run [^>]*' "$xml" | head -n 1 | grep -oE '(testcasecount|total|passed|failed|inconclusive|skipped)="[0-9]+"'
    echo "results: $xml"
}
date -u +"start %Y-%m-%dT%H:%M:%SZ"
tools/unity.sh check > "$out/check.log" 2>&1 \
    || { echo "STEP CHECK FAIL (see $out/check.log)"; tail -n 40 "$out/check.log"; exit 1; }
echo "STEP CHECK OK"; grep -E 'FFXU compile|error CS[0-9]+' "$out/check.log" | head -n 5
tools/unity.sh test EditMode 'AirshipMapSeam|MessageView|MapLayers|UiOrderTests' > "$out/test-filtered.log" 2>&1 \
    || { echo "STEP TEST-FILTERED FAIL (see $out/test-filtered.log)"; tail -n 40 "$out/test-filtered.log"; exit 1; }
echo "STEP TEST-FILTERED OK"; counts "$out/test-filtered.log"
tools/unity.sh test EditMode 'ClipOverride|Modding' > "$out/test-clipoverrides.log" 2>&1 \
    || { echo "STEP TEST-CLIPOVERRIDES FAIL (see $out/test-clipoverrides.log)"; tail -n 40 "$out/test-clipoverrides.log"; exit 1; }
echo "STEP TEST-CLIPOVERRIDES OK"; counts "$out/test-clipoverrides.log"
# RealDataIsolation runs around every test: shared code, so the full suite is the check (RULES, test only what you touch)
tools/unity.sh test EditMode > "$out/test-full.log" 2>&1 \
    || { echo "STEP TEST-FULL FAIL (see $out/test-full.log)"; tail -n 40 "$out/test-full.log"; exit 1; }
echo "STEP TEST-FULL OK"; counts "$out/test-full.log"
date -u +"end %Y-%m-%dT%H:%M:%SZ"
echo "ALL STEPS OK"
