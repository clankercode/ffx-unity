#!/usr/bin/env bash
# Every multiplayer test that reads another project's vectors, in one run, with what was not checked said out loud
# (lane mp-crossimpl-test-rig). Those tests skip themselves without their files, so a green run may have checked none.
#
#   tools/tests/mp_vectors.sh [--desktop-docs DIR] [--relay-docs DIR] [--relay-bin FILE] [--mapmark FILE] [--web DIR]
#                             [--fiends-recording FILE] [--require-all] [--no-native] [--filter EDITMODE-FILTER]
#   tools/tests/mp_vectors.sh --judge RESULTS.xml [--require-all]     reads an earlier EditMode run, and makes none
#
#   --desktop-docs DIR   the desktop mod's docs folder: FFXU_MP_VECTORS, and from it FFXU_TEST_PVP_VECTORS,
#                        FFXU_TEST_START_VECTORS and FFXU_TEST_BLITZ_VECTORS ({pvp,start,blitz}-vectors.json)
#   --relay-docs DIR     the relay's docs folder: FFXU_TEST_RELAY_VECTORS (proto2-vectors.json) and
#                        FFXU_TEST_{CHAT,PRESENCE,HANDOVER}_VECTORS ({chat,presence,handover}-vectors.json)
#   --relay-bin FILE     FFXU_TEST_RELAY_BIN, the relay program: it runs on a free port of 127.0.0.1 for the live tests
#   --mapmark FILE       FFXU_TEST_MAPMARK_VECTORS (mapmark-vectors.json)
#   --web DIR            FFXU_TEST_WEB_MP_DIR, the web client's ffx-mp folder, for the codec cross-check (needs Node)
#   --fiends-recording FILE  FFXU_TEST_FIENDS_RECORDING, a relay's recording. It holds a player's save, so nobody has
#                        to have one: --require-all does without it
#   --require-all        any other skipped test is a FAIL, and so is a variable whose tests did not run
#   --filter FILTER      other EditMode tests than those: 'Multiplayer|ModNet|StartCodec|SharedBattle' is all of the
#                        multiplayer ones (well over half an hour)
#   --no-native          leaves out the Rust tests that read FFXU_MP_VECTORS (the state hash, the monsters' stream)
#
# A variable that is set already wins over the folder. A file that is named and is not there is wrong use, no skip.
# Exit: 0 PASS, 1 FAIL, 2 wrong use. The last run's results and logs: .scratch/mp-vectors/.
set -euo pipefail
root=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)
usage() { sed -n '2,24p' "${BASH_SOURCE[0]}" | sed 's/^# \{0,1\}//' >&2; exit 2; }
die() { printf 'mp_vectors: %s\n' "$*" >&2; exit 2; }

files=(FFXU_TEST_RELAY_VECTORS FFXU_TEST_PVP_VECTORS FFXU_TEST_START_VECTORS FFXU_TEST_BLITZ_VECTORS FFXU_TEST_CHAT_VECTORS
    FFXU_TEST_PRESENCE_VECTORS FFXU_TEST_HANDOVER_VECTORS FFXU_TEST_MAPMARK_VECTORS FFXU_TEST_FIENDS_RECORDING)
# The EditMode tests each variable is for, by name (a regular expression each). The run's filter is made of these, and so is
# the verdict: a test that is renamed is missed under --require-all, and one that is new has to be named here.
reads=(
    'FFXU_TEST_RELAY_BIN=ModNetTransportTests[.]TestRelay'
    'FFXU_TEST_RELAY_VECTORS=[.](EveryVectorOfTheRelaysFile|TheRelaysVectorsDecode)'
    'FFXU_TEST_PVP_VECTORS=MultiplayerDuelsTests[.]TheVectorsOf'
    'FFXU_TEST_START_VECTORS=MultiplayerCoopTests[.]TheHeadOfThePublishedStarts'
    'FFXU_TEST_BLITZ_VECTORS=MultiplayerBlitzTests[.]The(VectorsOf|NumbersOfTheVectors)'
    'FFXU_MP_VECTORS=StartCodecTests[.]EveryVectorReads'
    'FFXU_TEST_CHAT_VECTORS=MultiplayerChatTests[.](TheRelaysChatVectors|TheLimitsAreTheRelays|TheRelaysTextPolicy|EveryPlaceIsInTheRegion)'
    'FFXU_TEST_PRESENCE_VECTORS=MultiplayerPresenceTests[.]TheRelaysPresenceVectors'
    'FFXU_TEST_HANDOVER_VECTORS=MultiplayerHandoverTests[.](TheJudgeAnswersEveryVector|EveryVectorCase)'
    'FFXU_TEST_MAPMARK_VECTORS=MultiplayerMarksTests[.]TheSharedMarkVectors'
    'FFXU_TEST_FIENDS_RECORDING=MultiplayerFiendsTests[.]TheDesktopModsOwnMessages'
    'FFXU_TEST_WEB_MP_DIR=MultiplayerCrossCodecTests[.]'
)
desktop='' relay_docs='' require=0 native=1 judge='' filter=$(IFS='|'; echo "${reads[*]#*=}")
while (( $# )); do
    case $1 in
        --require-all) require=1; shift; continue ;;
        --no-native) native=0; shift; continue ;;
        --desktop-docs|--relay-docs|--relay-bin|--mapmark|--web|--fiends-recording|--filter|--judge) (( $# > 1 )) || die "$1 needs a value" ;;
        *) usage ;;
    esac
    case $1 in
        --desktop-docs) desktop=$2 ;; --relay-docs) relay_docs=$2 ;; --filter) filter=$2 ;; --judge) judge=$2 ;;
        --relay-bin) export FFXU_TEST_RELAY_BIN=$2 ;; --mapmark) export FFXU_TEST_MAPMARK_VECTORS=$2 ;; --web) export FFXU_TEST_WEB_MP_DIR=$2 ;;
        --fiends-recording) export FFXU_TEST_FIENDS_RECORDING=$2 ;;
    esac
    shift 2
done

# What an EditMode run checked: RESULTS.xml REQUIRE(0|1) READS... A line per variable, then every skip and failure; exits 0 or 1.
verdict() {
    python3 -I - "$@" <<'PY'
import collections, re, sys
import xml.etree.ElementTree as ET
path, require = sys.argv[1], sys.argv[2] == "1"
READS = dict(read.split("=", 1) for read in sys.argv[3:])
EXCUSED = "FFXU_TEST_FIENDS_RECORDING"
try:
    run = ET.parse(path).getroot()
except (OSError, ET.ParseError) as e:
    print(f"FAIL: no whole EditMode results: {e}")
    sys.exit(1)
cases = [(c.get("fullname"), c.get("result"), " ".join((c.findtext("reason/message") or c.findtext("failure/message") or "").split()))
         for c in run.iter("test-case")]
count = collections.Counter(result for _, result, _ in cases)
bad = []
for variable, pattern in READS.items():
    of = collections.Counter(result for name, result, _ in cases if re.search(pattern, name))
    print(f"{variable}: {of['Passed']} passed, {of['Failed']} failed, {of['Skipped']} skipped")
    if require and not of["Passed"] and variable != EXCUSED:
        bad.append(f"no test of {variable} ran")
for name, result, why in cases:
    if result == "Passed":
        continue
    print(f"{result}: {name}: {why[:600]}")
    if result != "Skipped":
        bad.append(f"{name} {result.lower()}")
    elif require and EXCUSED not in why:
        bad.append(f"{name} was skipped")
print(f"EditMode: {len(cases)} tests, {count['Passed']} passed, {count['Failed']} failed, {count['Skipped']} skipped")
if not cases:
    bad.append("the filter found no test")
for why in bad:
    print("FAIL: " + why)
sys.exit(1 if bad else 0)
PY
}

if [[ -n $judge ]]; then
    status=0; verdict "$judge" "$require" "${reads[@]}" || status=1
    (( status )) || echo PASS
    exit "$status"
fi

from() { [[ -n ${!1:-} ]] || export "$1=$2"; } # a variable that is set wins
if [[ -n $desktop ]]; then
    from FFXU_MP_VECTORS "$desktop"
    for kind in pvp start blitz; do from "FFXU_TEST_${kind^^}_VECTORS" "$desktop/$kind-vectors.json"; done
fi
if [[ -n $relay_docs ]]; then
    from FFXU_TEST_RELAY_VECTORS "$relay_docs/proto2-vectors.json"
    for kind in chat presence handover; do from "FFXU_TEST_${kind^^}_VECTORS" "$relay_docs/$kind-vectors.json"; done
fi
absolute() { (cd -- "$(dirname -- "$1")" && printf '%s/%s\n' "$PWD" "$(basename -- "$1")"); } # the tests run in other folders
for name in "${files[@]}" FFXU_TEST_RELAY_BIN; do
    [[ -n ${!name:-} ]] || continue
    [[ -f ${!name} ]] || die "$name names no file: ${!name}"
    export "$name=$(absolute "${!name}")"
done
[[ -z ${FFXU_TEST_RELAY_BIN:-} || -x $FFXU_TEST_RELAY_BIN ]] || die "FFXU_TEST_RELAY_BIN is no program: $FFXU_TEST_RELAY_BIN"
if [[ -n ${FFXU_MP_VECTORS:-} ]]; then
    for file in start hash-no-cues parity-v2; do
        [[ -f $FFXU_MP_VECTORS/$file-vectors.json ]] || die "FFXU_MP_VECTORS has no $file-vectors.json: $FFXU_MP_VECTORS"
    done
    FFXU_MP_VECTORS=$(cd -- "$FFXU_MP_VECTORS" && pwd); export FFXU_MP_VECTORS
fi
if [[ -n ${FFXU_TEST_WEB_MP_DIR:-} ]]; then
    [[ -f $FFXU_TEST_WEB_MP_DIR/session.mjs ]] || die "FFXU_TEST_WEB_MP_DIR has no session.mjs: $FFXU_TEST_WEB_MP_DIR"
    command -v "${FFXU_TEST_NODE:-node}" > /dev/null || die "FFXU_TEST_WEB_MP_DIR needs Node (FFXU_TEST_NODE names another one)"
    FFXU_TEST_WEB_MP_DIR=$(cd -- "$FFXU_TEST_WEB_MP_DIR" && pwd); export FFXU_TEST_WEB_MP_DIR
fi

out=$root/.scratch/mp-vectors
mkdir -p "$out"
rm -f -- "$out"/{editmode.log,editmode.xml,native.log,summary.txt}
status=0

echo "mp_vectors: EditMode (log: $out/editmode.log)"
run=("$root/tools/unity.sh" test EditMode "$filter")
[[ -z ${FFXU_TEST_RELAY_BIN:-} ]] || run=("$root/tools/tests/net_relay_tests.sh" "$filter")
ran=0
"${run[@]}" > "$out/editmode.log" 2>&1 || ran=$?
results=$(sed -n 's/^EditMode results: //p' "$out/editmode.log" | head -n 1)
[[ -z $results || ! -s $results ]] || mv -f -- "$results" "$out/editmode.xml"
verdict "$out/editmode.xml" "$require" "${reads[@]}" > "$out/summary.txt" || status=1
# an editor that failed although every test in its results passed is no pass either
(( ran == 0 || status )) || { echo "FAIL: the EditMode run ended with $ran" >> "$out/summary.txt"; status=1; }

if (( native )); then
    if [[ -n ${FFXU_MP_VECTORS:-} ]]; then
        echo "mp_vectors: the Rust tests of the published vectors (log: $out/native.log)"
        ran=0
        "$root/tools/native.sh" test linux -p ffx-unity-core --lib published_vectors -- --nocapture > "$out/native.log" 2>&1 || ran=$?
        said=$(grep -E '^test result: ' "$out/native.log" | tail -n 1) || true
        # (each test says so itself, and passes; native.sh's own last line counts the tests that want the game)
        skipped=$(grep -v '^native test: ' "$out/native.log" | grep -ciE 'skip(ped)? \(') || true
        echo "native: ${said:-no result} ($skipped of them skipped)" >> "$out/summary.txt"
        passed=$(sed -nE 's/^test result: ok\. ([0-9]+) passed.*/\1/p' "$out/native.log" | tail -n 1)
        if (( ran || skipped )) || [[ ${passed:-0} == 0 ]]; then
            echo "FAIL: the Rust tests of the published vectors ($out/native.log)" >> "$out/summary.txt"; status=1
        fi
    else
        echo "native: not run (FFXU_MP_VECTORS is unset)" >> "$out/summary.txt"
        (( ! require )) || { echo "FAIL: the Rust tests of the published vectors were not run" >> "$out/summary.txt"; status=1; }
    fi
fi
(( status )) || echo PASS >> "$out/summary.txt"
cat "$out/summary.txt"
exit "$status"
