#!/usr/bin/env bash
# Tests of tools/tests/mp_vectors.sh, mp_cross_smoke.sh and mp_cross_peer.mjs without Unity, a relay or the web client (lane
# mp-crossimpl-test-rig): what is refused, that a skip or any one missing test is a FAIL under --require-all, the judge, and
# whole runs over stand-ins that check that nothing outlives a script that was stopped.
#   tools/tests/test_mp_cross.sh
set -euo pipefail
here=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
t=$(mktemp -d)
left() { # what still runs of the stand-in runs below, wherever it hangs now: each has STUB in its environment
    python3 -I - "$t" "$@" <<'PY'
import os, signal, sys
mark = b"STUB=" + sys.argv[1].encode()
for pid in filter(str.isdigit, os.listdir("/proc")):
    try:
        with open(f"/proc/{pid}/environ", "rb") as f:
            if mark not in f.read().split(b"\0"): continue
        with open(f"/proc/{pid}/cmdline", "rb") as f: print(pid, f.read().replace(b"\0", b" ").decode())
        if sys.argv[2:]: os.kill(int(pid), signal.SIGKILL)
    except OSError: pass
PY
}
trap 'left kill > /dev/null; rm -rf -- "$t"' EXIT
for name in $(compgen -e FFXU_ || true); do unset "$name"; done
passed=0
bad() { printf 'FAIL: %s\n' "$*" >&2; exit 1; }
gives() { # STATUS TEXT COMMAND...: its exit status, and a line of what it says
    local want=$1 text=$2 status=0; shift 2
    "$@" > "$t/out" 2>&1 < /dev/null || status=$?
    [[ $status == "$want" ]] || bad "$* gave $status, not $want: $(cat "$t/out")"
    grep -qF -- "$text" "$t/out" || bad "$*: no '$text' in: $(cat "$t/out")"
    passed=$((passed + 1))
}

# ---- the vector gate: wrong use ---------------------------------------------------------------------------------------
v=$here/mp_vectors.sh
gives 2 "Every multiplayer test" "$v" --what
gives 2 "needs a value" "$v" --relay-bin
gives 2 "FFXU_TEST_PVP_VECTORS names no file" "$v" --desktop-docs "$t"
gives 2 "FFXU_TEST_RELAY_VECTORS names no file" "$v" --relay-docs "$t"
gives 2 "FFXU_TEST_MAPMARK_VECTORS names no file" "$v" --mapmark "$t/none"
gives 2 "has no session.mjs" "$v" --web "$t"
echo > "$t/relay"
gives 2 "is no program" "$v" --relay-bin "$t/relay"
gives 2 "has no start-vectors.json" env FFXU_MP_VECTORS="$t" "$v"

# ---- the vector gate: its verdict -------------------------------------------------------------------------------------
all=('ModNetTransportTests.TestRelayAnswersHelloPingAndARoom("tcp")' 'ModNetTransportTests.TestRelayAnswersHelloPingAndARoom("ws")'
    ModNetTransportTests.TestRelayWithAnUntrustedCertificateIsRefused ModNetSessionTests.EveryVectorOfTheRelaysFileThatIsTheClientsHolds
    MultiplayerModTests.TheRelaysVectorsDecodeAndEncodeByteForByte
    MultiplayerDuelsTests.TheVectorsOf{ChannelNineReadAndAreWrittenTheSame,TheOpponentBlockReadOrAreNoDuel,TheDraftGoTheSameWay}
    MultiplayerDuelsTests.TheVectorsOfTheRulesByteAreRefusedAndNoOther
    PvpVectorsTests.{NoSectionOfTheFileIsLeftOut,Sync,Grid,Draft,Result,Messages,OpponentBlocks,Rules,Hash}
    MultiplayerCoopTests.TheHeadOfThePublishedStartsIsRead
    MultiplayerBlitzTests.{TheVectorsOfChannelTenReadAndAreWrittenTheSame,TheNumbersOfTheVectorsAreOurs,TheVectorsOfTeamBsPicksAreJudgedTheSame}
    StartCodecTests.EveryVectorReadsAndIsWrittenBackByteForByte
    MultiplayerChatTests.{TheRelaysChatVectorsReadAndWriteBitForBit,TheLimitsAreTheRelaysOwn,TheRelaysTextPolicyIsOurs}
    MultiplayerChatTests.EveryPlaceIsInTheRegionOfTheRelaysTable MultiplayerPresenceTests.TheRelaysPresenceVectorsDecodeBitForBitAndEncodeAgain
    MultiplayerHandoverTests.{TheJudgeAnswersEveryVectorCaseByItsRow,EveryVectorCaseGoesThroughTheRoomToTheWire}
    MultiplayerMarksTests.TheSharedMarkVectorsDecodeAndEncodeByteForByte
    MultiplayerCrossCodecTests.{WhatFfxuWritesTheWebClientReads,WhatTheWebClientWritesFfxuReads}AndWritesBackTheSame
    MultiplayerCrossCodecTests.{TheLeastGilThereIsReadsAndIsNotWritten,TheRulesThatDifferAreTheKnownOnes})
recording=MultiplayerFiendsTests.TheDesktopModsOwnMessagesReadAndWriteByteForByte
results() { # NAME=RESULT[:WHY]...: a results file in which every other test passed (gone: not there; as:NAME: passed as that)
    local name one result why
    echo '<test-run>'
    for name in "${all[@]}" "$recording"; do
        result=Passed why=''
        for one in "$@"; do
            [[ ${one%%=*} == "$name" ]] || continue
            result=${one#*=}; [[ $result != *:* ]] || { why=${result#*:}; result=${result%%:*}; }
        done
        case $result in gone) continue ;; as) name=$why result=Passed why='' ;; esac
        echo "<test-case fullname=\"FFXU.Tests.${name//\"/"&quot;"}\" result=\"$result\"><reason><message>$why</message></reason></test-case>"
    done
    echo '</test-run>'
}
fails() { gives 1 "$1" "$v" --judge "$t/r.xml" --require-all; } # what is in r.xml, and why
results > "$t/r.xml"
gives 0 "EditMode: 36 tests, 36 passed, 0 failed, 0 skipped" "$v" --judge "$t/r.xml" --require-all
gives 0 "FFXU_TEST_PVP_VECTORS: 13 of 13 passed, 0 failed, 0 skipped" "$v" --judge "$t/r.xml" --require-all
marks=MultiplayerMarksTests.TheSharedMarkVectorsDecodeAndEncodeByteForByte
results $marks=Skipped:unset > "$t/r.xml"
gives 0 "Skipped: FFXU.Tests.$marks: unset" "$v" --judge "$t/r.xml"
fails "FAIL: FFXU.Tests.$marks was skipped"
# any one test, whatever others its variable has: not there, under another name, or skipped
for name in "${all[@]}"; do
    results "$name=gone" > "$t/r.xml"; fails " in the table, and "
    results "$name=as:ModNetTests.Renamed" > "$t/r.xml"; fails " in the table, and "
    results "$name=Skipped:unset" > "$t/r.xml"; fails "FAIL: FFXU.Tests.$name was skipped"
    # the recording's excuse is the recording's alone
    results "$name=Skipped:FFXU_TEST_FIENDS_RECORDING is unset" > "$t/r.xml"; fails "FAIL: FFXU.Tests.$name was skipped"
done
results PvpVectorsTests.Hash=gone > "$t/r.xml"
fails "FAIL: FFXU_TEST_PVP_VECTORS has 9 of PvpVectorsTests[.] in the table, and 8 passed"
gives 0 "FFXU_TEST_PVP_VECTORS: 12 of 13 passed" "$v" --judge "$t/r.xml"
all+=(PvpVectorsTests.AnotherOne); results > "$t/r.xml"; unset 'all[-1]' # a new one belongs in the table
fails "FAIL: FFXU_TEST_PVP_VECTORS has 9 of PvpVectorsTests[.] in the table, and 10 passed"
results "$recording"="Skipped:FFXU_TEST_FIENDS_RECORDING is unset" > "$t/r.xml"
gives 0 "1 skipped" "$v" --judge "$t/r.xml" --require-all
results "$recording"="Skipped:another reason" > "$t/r.xml"; fails "ByteForByte was skipped"
results "$recording"=gone > "$t/r.xml"; fails "FAIL: FFXU_TEST_FIENDS_RECORDING has 1 of"
for result in Failed Inconclusive; do
    results MultiplayerChatTests.TheRelaysTextPolicyIsOurs="$result:a byte" > "$t/r.xml"
    gives 1 "$result: FFXU.Tests.MultiplayerChatTests.TheRelaysTextPolicyIsOurs: a byte" "$v" --judge "$t/r.xml"
done
echo '<test-run></test-run>' > "$t/r.xml"
gives 1 "the filter found no test" "$v" --judge "$t/r.xml"
echo '<test-run>' > "$t/r.xml"
gives 1 "no whole EditMode results" "$v" --judge "$t/r.xml"
gives 1 "no whole EditMode results" "$v" --judge "$t/none.xml"

# The table and the test sources: every pattern finds as many tests as the table says (a TestCase is one each), those tests are
# the names above, and no other test class reads one of the variables.
sed -nE "s/^    '(FFXU_[A-Z_]+=[0-9]+ .*)'$/\1/p" "$v" > "$t/table"
printf '%s\n' "${all[@]%%(*}" "$recording" | sort -u > "$t/names"
python3 -I - "$here/../../unity/FFXUnity/Assets/FFXU/Tests/EditMode" "$t/table" "$t/names" <<'PY' || bad "the table of mp_vectors.sh and the tests differ"
import pathlib, re, sys
folder, table, names = sys.argv[1:]
rows = [re.fullmatch(r"(\w+)=(\d+) (.+)", line).groups() for line in open(table).read().splitlines()]
variables, tests, readers = {row[0] for row in rows}, [], set()
for path in sorted(pathlib.Path(folder).glob("*.cs")):
    of, cases = None, 0
    for line in path.read_text(encoding="utf-8").splitlines():
        if line.lstrip().startswith("//"): continue
        of = (re.match(r"    (?:[a-z]+ )*class (\w+)", line) or [None, of])[1] # (not one inside it, a helper)
        if variables & set(re.findall(r'"(FFXU_\w+)"', line)): readers.add(path.stem)
        cases += len(re.findall(r"\[(?:Test|TestCase\(.*\))[\],]", line))
        method = re.search(r"\bpublic (?:async )?[\w<>]+ (\w+)\(", line)
        if method: tests += [f"FFXU.Tests.{of}.{method[1]}"] * cases; cases = 0
wrong, found = [], set()
for variable, many, pattern in rows:
    hits = [name for name in tests if re.search(pattern, name)]
    found.update(name.removeprefix("FFXU.Tests.") for name in hits)
    if len(hits) != int(many): wrong.append(f"{variable}={many} {pattern}: the sources have {len(hits)}: {sorted(set(hits))}")
if len(rows) < 14: wrong.append(f"only {len(rows)} rows were read")
wrong += [f"{name} reads another project's file, and the table has nothing of it" for name in sorted(readers - {n.split(".")[0] for n in found})]
wrong += [f"{name}: in the sources or in this script only" for name in sorted(found ^ set(open(names).read().split()))]
print("\n".join(wrong), file=sys.stderr)
sys.exit(1 if wrong else 0)
PY
passed=$((passed + 1))
rust=$(grep -rhE '^ *fn \w*published_vectors\w*\(' "$here/../../native/ffx-unity-core/src" | wc -l)
[[ $rust == "$(sed -n 's/^rust_tests=\([0-9]*\).*/\1/p' "$v")" ]] || bad "$rust Rust tests have published_vectors in their names"
passed=$((passed + 1))

# ---- stopped in the middle: whole runs over stand-ins -----------------------------------------------------------------
# A checkout of the scripts with stand-ins for tools/unity.sh, native.sh, mp-pair.sh, the relay and Node. As the real ones,
# the first two pass no signal on; mp-pair.sh takes a while to end its player. Each writes a line to `up` once it runs.
r=$t/repo
mkdir -p "$r/tools/tests"
cp "$here"/{mp_vectors,net_relay_tests,mp_cross_smoke}.sh "$here/mp_cross_peer.mjs" "$r/tools/tests/"
cat > "$r/relay" <<'EOF'
#!/usr/bin/env python3
import os, socket, sys, time
print("relay", file=open(os.environ["STUB"] + "/up", "a"))
time.sleep(float(os.environ.get("STUB_LATE", "0")))
host, port = sys.argv[sys.argv.index("--bind") + 1].split(":")
s = socket.create_server((host, int(port)))
while True: s.accept()[0].close()
EOF
cat > "$r/tools/unity.sh" <<'EOF'
#!/usr/bin/env bash
set -euo pipefail
trap 'echo gone >> "$STUB/up"' EXIT
bash -c '[[ -z ${STUB_DEAF:-} ]] || trap "" TERM; echo editor >> "$STUB/up"; sleep 300 & while :; do wait; done' _ "$@"
EOF
sed 's/editor/cargo/' "$r/tools/unity.sh" > "$r/tools/native.sh"
{ sed '$d' "$here/../mp-pair.sh"; cat <<'EOF'
[[ ${BASH_SOURCE[0]} == "$0" ]] || return 0
trap 'sleep 1; kill "$player"; wait "$player" || true; echo "the player has quit"' EXIT
trap 'exit 130' INT; trap 'exit 143' TERM; trap 'exit 129' HUP
sleep 300 & player=$!
echo "mp-pair --bot, logs in $STUB"; echo pair >> "$STUB/up"
wait "$player"
EOF
} > "$r/tools/mp-pair.sh"
cat > "$r/node" <<'EOF'
#!/usr/bin/env bash
[[ $1 != -e ]] || exit 0
echo peer >> "$STUB/up"
exec sleep 300
EOF
chmod +x "$r"/{relay,node} "$r"/tools/*.sh
mkdir "$r/web"; : > "$r/web/session.mjs"
for f in start hash-no-cues parity-v2; do echo '{}' > "$r/web/$f-vectors.json"; done
stopped() { # SIGNAL[:group] STATUS WHEN[xN] [VARIABLE=...]... -- SCRIPT [ARGUMENT...]: the signal goes out once `up` says WHEN
    local signal=$1 want=$2 when=$3 run status=0 i rest; shift 3
    local with=()
    while [[ $1 != -- ]]; do with+=("$1"); shift; done; shift
    : > "$t/up"
    # in a session of its own, where a Ctrl-C reaches all (:group); what bash starts in the background would ignore INT
    env STUB="$t" FFXU_TEST_RELAY_BIN="$r/relay" FFXU_TEST_NODE="$r/node" FFXU_TEST_WEB_MP_DIR="$r/web" "${with[@]}" \
        python3 -I -c 'import os, signal, sys
os.setsid(); signal.signal(signal.SIGINT, signal.SIG_DFL); os.execvp(sys.argv[1], sys.argv[1:])' "$r/tools/tests/$1" "${@:2}" > "$t/out" 2>&1 < /dev/null &
    run=$!
    for i in $(seq 300); do ! grep -qx "$when" "$t/up" || break; sleep 0.05; done
    grep -qx "$when" "$t/up" || bad "$*: no $when: $(cat "$t/out")"
    if [[ $signal == *:group ]]; then kill -"${signal%:*}" -- "-$run"; else kill -"$signal" "$run"; fi
    wait "$run" || status=$?
    [[ $status == "$want" ]] || bad "$* gave $status after $signal, not $want: $(cat "$t/out")"
    for i in $(seq 10); do rest=$(left | grep -vE "${spared:-^$}" || true); [[ -n $rest ]] || break; sleep 0.05; done # (a tee reads its end of file)
    [[ -z $rest ]] || bad "$* left after $signal at $when: $rest"
    passed=$((passed + 1))
}
if command -v openssl > /dev/null; then # (for the TLS peer of net_relay_tests.sh)
    for signal in TERM:143 HUP:129 INT:130 INT:group:130; do
        stopped "${signal%:*}" "${signal##*:}" editor -- mp_vectors.sh --no-native
        grep -qx gone "$t/up" || bad "tools/unity.sh did not come to its own clean-up"
    done
    stopped TERM 143 relay STUB_LATE=1 -- mp_vectors.sh
    # the licence client below our editor serves the other editors of this machine too
    printf '#!/bin/bash\necho licence >> "$STUB/up"\nsleep 300\n' > "$r/Unity.Licensing.Client"; chmod +x "$r/Unity.Licensing.Client"
    sed -i.whole "s|^bash -c '|&\"$r/Unity.Licensing.Client\" \& |" "$r/tools/unity.sh"
    spared='/Unity\.Licensing\.Client |^[0-9]+ sleep 300 $' stopped TERM 143 licence -- mp_vectors.sh
    [[ $(left kill | grep -c /Unity.Licensing.Client) == 1 ]] || bad "the licence client was ended with the editor"
    passed=$((passed + 1))
    mv "$r/tools/unity.sh.whole" "$r/tools/unity.sh"
    stopped TERM 143 editor STUB_DEAF=1 MP_VECTORS_TERM_WAIT=1 -- mp_vectors.sh
fi
stopped TERM 143 editor FFXU_TEST_RELAY_BIN= -- mp_vectors.sh
sed -i 's/^bash -c .*/echo cargo-next/' "$r/tools/unity.sh" # an editor that is done, so that cargo's turn comes
stopped TERM 143 cargo FFXU_TEST_RELAY_BIN= FFXU_MP_VECTORS="$r/web" -- mp_vectors.sh
for signal in TERM:143 HUP:129 INT:130 INT:group:130; do
    for way in '' --web-host; do stopped "${signal%:*}" "${signal##*:}" peer -- mp_cross_smoke.sh $way; done
    stopped "${signal%:*}" "${signal##*:}" relay -- mp_cross_smoke.sh --relay-only
    stopped "${signal%:*}" "${signal##*:}" pair -- mp_cross_smoke.sh --with-ffxu
    grep -qx "the player has quit" "$t/out" || bad "tools/mp-pair.sh did not come to its own clean-up: $(cat "$t/out")"
    [[ -z $(ls -d "$r"/.scratch/mp-cross/*/bin 2> /dev/null) ]] || bad "the stand-in bot's folder stays"
done
stopped TERM 143 relay STUB_LATE=1 -- mp_cross_smoke.sh

# ---- the smoke: wrong use ---------------------------------------------------------------------------------------------
s=$here/mp_cross_smoke.sh
gives 2 "The web client over a relay" "$s" --what
gives 2 "The web client over a relay" "$s" --relay-only more
gives 2 "set FFXU_TEST_RELAY_BIN" "$s"
gives 2 "is no program" env FFXU_TEST_RELAY_BIN="$t/relay" "$s"
if ! command -v node > /dev/null; then echo "PASS ($passed checks; no Node here, so the peer was not tried)"; exit 0; fi
gives 2 "set FFXU_TEST_WEB_MP_DIR" env FFXU_TEST_RELAY_BIN=/bin/true "$s"
gives 2 "has no session.mjs" env FFXU_TEST_RELAY_BIN=/bin/true FFXU_TEST_WEB_MP_DIR="$t" "$s"

# ---- the peer ---------------------------------------------------------------------------------------------------------
p=("$(command -v node)" "$here/mp_cross_peer.mjs")
gives 2 "a role: smoke, host, bot, judge, codec" "${p[@]}"
gives 2 "a role: smoke, host, bot, judge, codec" "${p[@]}" constructor
at=@ # apart: the privacy check takes the address below for an e-mail one
for url in wss://relay.example/ffxmp ws://relay.example:80/ffxmp ws://10.0.0.2:4000/ffxmp ws://localhost:4000/ffxmp ws://127.0.0.1/ffxmp \
    ws://127.0.0.1:70000/ffxmp "ws://127.0.0.1:4000${at}relay.example/ffxmp" ws://127.0.0.1.relay.example:4000/ffxmp ws://127.0.0.1:4000/ffxmp/x; do
    gives 2 "a relay on this machine only" "${p[@]}" smoke --relay "$url"
    gives 2 "a relay on this machine only" "${p[@]}" host --relay "$url"
done
gives 2 "a relay on this machine only" "${p[@]}" bot --server relay.example:4000
gives 2 "set FFXU_TEST_WEB_MP_DIR" "${p[@]}" smoke --relay ws://127.0.0.1:4000/ffxmp
gives 2 "no such option" "${p[@]}" bot --what 1
gives 2 "--battle is coop, fiends or off" "${p[@]}" bot --server 127.0.0.1:4000 --battle hunt
gives 2 "--center is x,y,z" "${p[@]}" bot --server 127.0.0.1:4000 --center 1,2
for model in 65536 1.5 -1 yuna; do
    gives 2 "--model is" "${p[@]}" bot --server 127.0.0.1:4000 "--model=$model"
    gives 2 "--model is" "${p[@]}" host --relay ws://127.0.0.1:4000/ffxmp "--model=$model"
done

line() { printf '{"type":"Relayed","from":%s,"channel":%s,"payload_hex":"01ff"%s}\n' "$1" "$2" "$3"; }
who='{"type":"RoomJoined","members":[{"id":5,"name":"PairA"},{"id":6,"name":"WebBot"}]}'
{ echo "$who"; for _ in 1 2 3; do line 5 1 ',"read":true'; done; line 6 6 ',"read":false'; line 5 240 ''; echo '{"type":"Rel'; } > "$t/bot.jsonl"
gives 0 "channel 240: the web client read 0, dropped 0, has no reader for 1" "${p[@]}" judge "$t/bot.jsonl" PairA
gives 1 "FAIL" "${p[@]}" judge "$t/bot.jsonl" Nobody
line 5 6 ',"read":false' >> "$t/bot.jsonl"
gives 1 "first dropped: 01ff" "${p[@]}" judge "$t/bot.jsonl" PairA
echo "PASS ($passed checks)"
