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
#   --require-all        any other skipped test is a FAIL, and so is one that is gone, renamed or new: the table below says
#                        how many tests each variable has
#   --filter FILTER      other EditMode tests than those: 'Multiplayer|ModNet|StartCodec|SharedBattle' is all of the
#                        multiplayer ones (well over half an hour)
#   --no-native          leaves out the Rust tests that read FFXU_MP_VECTORS (the state hash, the monsters' stream)
#
# A variable that is set already wins over the folder. A file that is named and is not there is wrong use, no skip.
# Exit: 0 PASS, 1 FAIL, 2 wrong use. The last run's results and logs: .scratch/mp-vectors/. Ctrl-C, TERM and HUP end all that
# it started (relay, editor, cargo) before it goes; that can take 10 s.
set -euo pipefail
root=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)
usage() { sed -n '2,26p' "${BASH_SOURCE[0]}" | sed 's/^# \{0,1\}//' >&2; exit 2; }
die() { printf 'mp_vectors: %s\n' "$*" >&2; exit 2; }

files=(FFXU_TEST_RELAY_VECTORS FFXU_TEST_PVP_VECTORS FFXU_TEST_START_VECTORS FFXU_TEST_BLITZ_VECTORS FFXU_TEST_CHAT_VECTORS
    FFXU_TEST_PRESENCE_VECTORS FFXU_TEST_HANDOVER_VECTORS FFXU_TEST_MAPMARK_VECTORS FFXU_TEST_FIENDS_RECORDING)
# The EditMode tests each variable is for: VARIABLE=HOW-MANY PATTERN, a regular expression for their full names; a variable
# may have several. The run's filter is made of these, and so is the verdict: under --require-all each pattern has to find
# exactly so many that passed. tools/tests/test_mp_cross.sh holds the table to the test sources.
reads=(
    'FFXU_TEST_RELAY_BIN=3 ModNetTransportTests[.]TestRelay'
    'FFXU_TEST_RELAY_VECTORS=1 ModNetSessionTests[.]EveryVectorOfTheRelaysFile'
    'FFXU_TEST_RELAY_VECTORS=1 MultiplayerModTests[.]TheRelaysVectorsDecode'
    'FFXU_TEST_PVP_VECTORS=4 MultiplayerDuelsTests[.]TheVectorsOf'
    'FFXU_TEST_PVP_VECTORS=9 PvpVectorsTests[.]'
    'FFXU_TEST_START_VECTORS=1 MultiplayerCoopTests[.]TheHeadOfThePublishedStarts'
    'FFXU_TEST_BLITZ_VECTORS=3 MultiplayerBlitzTests[.]The(VectorsOf|NumbersOfTheVectors)'
    'FFXU_MP_VECTORS=1 StartCodecTests[.]EveryVectorReads'
    'FFXU_TEST_CHAT_VECTORS=4 MultiplayerChatTests[.](TheRelaysChatVectors|TheLimitsAreTheRelays|TheRelaysTextPolicy|EveryPlaceIsInTheRegion)'
    'FFXU_TEST_PRESENCE_VECTORS=1 MultiplayerPresenceTests[.]TheRelaysPresenceVectors'
    'FFXU_TEST_HANDOVER_VECTORS=2 MultiplayerHandoverTests[.](TheJudgeAnswersEveryVector|EveryVectorCase)'
    'FFXU_TEST_MAPMARK_VECTORS=1 MultiplayerMarksTests[.]TheSharedMarkVectors'
    'FFXU_TEST_FIENDS_RECORDING=1 MultiplayerFiendsTests[.]TheDesktopModsOwnMessages'
    'FFXU_TEST_WEB_MP_DIR=4 MultiplayerCrossCodecTests[.]'
)
rust_tests=4 # and the Rust ones of FFXU_MP_VECTORS, `published_vectors` in their names
desktop='' relay_docs='' require=0 native=1 judge='' filter=$(IFS='|'; echo "${reads[*]#* }")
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
READS = collections.defaultdict(list) # variable: (how many, pattern)...
for variable, many, pattern in (re.fullmatch(r"(\w+)=(\d+) (.+)", read).groups() for read in sys.argv[3:]):
    READS[variable].append((int(many), pattern))
EXCUSED = "FFXU_TEST_FIENDS_RECORDING"
def excused(name, why): # that variable's own test, for want of that variable
    return EXCUSED in why and any(re.search(pattern, name) for _, pattern in READS[EXCUSED])
try:
    run = ET.parse(path).getroot()
except (OSError, ET.ParseError) as e:
    print(f"FAIL: no whole EditMode results: {e}")
    sys.exit(1)
cases = [(c.get("fullname"), c.get("result"), " ".join((c.findtext("reason/message") or c.findtext("failure/message") or "").split()))
         for c in run.iter("test-case")]
count = collections.Counter(result for _, result, _ in cases)
bad = []
for variable, patterns in READS.items():
    of = collections.Counter()
    for many, pattern in patterns:
        found = [case for case in cases if re.search(pattern, case[0])]
        of.update(result for _, result, _ in found)
        good = sum(result == "Passed" or result == "Skipped" and excused(name, why) for name, result, why in found)
        if require and good != many:
            bad.append(f"{variable} has {many} of {pattern} in the table, and {good} passed")
    print(f"{variable}: {of['Passed']} of {sum(many for many, _ in patterns)} passed, {of['Failed']} failed, {of['Skipped']} skipped")
for name, result, why in cases:
    if result == "Passed":
        continue
    print(f"{result}: {name}: {why[:600]}")
    if result != "Skipped":
        bad.append(f"{name} {result.lower()}")
    elif require and not excused(name, why):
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

# Whatever ends this script ends what it started. The scripts between here and the editor pass no signal on (a TERM ends each
# of them at once, and what it waited for runs on), so every process below gets a TERM of its own, by its PID, and what still
# lives after 10 s a KILL: a busy editor does not heed the TERM. They are all held (STOP) until each has its TERM, so that none
# starts another meanwhile. It is a TERM after Ctrl-C too: bash has what it starts in the background ignore INT.
# Unity's licence client is left alone: one serves every editor of this user, whichever of them started it, so it may be below
# ours while other lanes' editors use it.
family() { # PID...: those that live, and all that live below them
    ps -eo pid=,ppid=,stat=,comm= | awk -v roots="$*" '
        $3 !~ /^[ZX]/ && $4 !~ /^Unity\.Licensing/ { parent[$1] = $2 }
        END {
            n = split(roots, root, " ")
            for (i = 1; i <= n; i++) if (root[i] in parent) own[root[i]]
            do { more = 0; for (pid in parent) if (!(pid in own) && parent[pid] in own) { own[pid]; more = 1 } } while (more)
            for (pid in own) print pid
        }' | sort -n
}
stop() {
    local pids='' now until=$((SECONDS + ${MP_VECTORS_TERM_WAIT:-10})) # (less in the tests only)
    trap '' INT TERM HUP
    set +e
    while now=$(family $(jobs -p)); [[ $now != "$pids" ]]; do pids=$now; kill -STOP $pids 2> /dev/null; done
    [[ -n $pids ]] || return 0
    kill -TERM $pids 2> /dev/null
    kill -CONT $pids 2> /dev/null
    # (what turns up now is their own clean-up, so it is left alone)
    while pids=$(family $pids); [[ -n $pids ]] && (( SECONDS < until )); do sleep 0.2; done
    while [[ -n $pids ]] && (( SECONDS < until + 5 )); do kill -KILL $pids 2> /dev/null; sleep 0.2; pids=$(family $pids); done
    [[ -n $pids ]] || wait
    echo "mp_vectors: stopped${pids:+, but these still run:} ${pids//$'\n'/ }" >&2
}
trap stop EXIT
trap 'exit 130' INT; trap 'exit 143' TERM; trap 'exit 129' HUP

out=$root/.scratch/mp-vectors
mkdir -p "$out"
rm -f -- "$out"/{editmode.log,editmode.xml,native.log,summary.txt}
status=0

echo "mp_vectors: EditMode (log: $out/editmode.log)"
run=("$root/tools/unity.sh" test EditMode "$filter")
[[ -z ${FFXU_TEST_RELAY_BIN:-} ]] || run=("$root/tools/tests/net_relay_tests.sh" "$filter")
ran=0
"${run[@]}" > "$out/editmode.log" 2>&1 & # (a trap waits for the end of a command in the foreground)
wait "$!" || ran=$?
results=$(sed -n 's/^EditMode results: //p' "$out/editmode.log" | head -n 1)
[[ -z $results || ! -s $results ]] || mv -f -- "$results" "$out/editmode.xml"
verdict "$out/editmode.xml" "$require" "${reads[@]}" > "$out/summary.txt" || status=1
# an editor that failed although every test in its results passed is no pass either
(( ran == 0 || status )) || { echo "FAIL: the EditMode run ended with $ran" >> "$out/summary.txt"; status=1; }

if (( native )); then
    if [[ -n ${FFXU_MP_VECTORS:-} ]]; then
        echo "mp_vectors: the Rust tests of the published vectors (log: $out/native.log)"
        ran=0
        "$root/tools/native.sh" test linux -p ffx-unity-core --lib published_vectors -- --nocapture > "$out/native.log" 2>&1 &
        wait "$!" || ran=$?
        said=$(grep -E '^test result: ' "$out/native.log" | tail -n 1) || true
        # (each test says so itself, and passes; native.sh's own last line counts the tests that want the game)
        skipped=$(grep -v '^native test: ' "$out/native.log" | grep -ciE 'skip(ped)? \(') || true
        echo "native: ${said:-no result} ($skipped of them skipped)" >> "$out/summary.txt"
        passed=$(sed -nE 's/^test result: ok\. ([0-9]+) passed.*/\1/p' "$out/native.log" | tail -n 1)
        if (( ran || skipped || ! ${passed:-0} || require && passed != rust_tests )); then
            echo "FAIL: the Rust tests of the published vectors, ${passed:-0} of $rust_tests passed ($out/native.log)" >> "$out/summary.txt"; status=1
        fi
    else
        echo "native: not run (FFXU_MP_VECTORS is unset)" >> "$out/summary.txt"
        (( ! require )) || { echo "FAIL: the Rust tests of the published vectors were not run" >> "$out/summary.txt"; status=1; }
    fi
fi
(( status )) || echo PASS >> "$out/summary.txt"
cat "$out/summary.txt"
exit "$status"
