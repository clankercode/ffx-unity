#!/usr/bin/env bash
# Tests of tools/tests/mp_vectors.sh, mp_cross_smoke.sh and mp_cross_peer.mjs without Unity, a relay or the web client (lane
# mp-crossimpl-test-rig): what is refused, that a skip or a missing test is a FAIL under --require-all, and the judge.
#   tools/tests/test_mp_cross.sh
set -euo pipefail
here=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
t=$(mktemp -d)
trap 'rm -rf -- "$t"' EXIT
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
all=(ModNetTransportTests.TestRelayAnswers ModNetSessionTests.EveryVectorOfTheRelaysFileThatIsTheClientsHolds
    MultiplayerModTests.TheRelaysVectorsDecodeAndEncodeByteForByte MultiplayerDuelsTests.TheVectorsOfTheDraftGoTheSameWay
    MultiplayerCoopTests.TheHeadOfThePublishedStartsIsRead MultiplayerBlitzTests.TheNumbersOfTheVectorsAreOurs
    StartCodecTests.EveryVectorReadsAndIsWrittenBackByteForByte MultiplayerChatTests.TheRelaysTextPolicyIsOurs
    MultiplayerPresenceTests.TheRelaysPresenceVectorsDecode MultiplayerHandoverTests.EveryVectorCaseGoes
    MultiplayerMarksTests.TheSharedMarkVectorsDecode MultiplayerCrossCodecTests.WhatFfxuWrites)
recording=MultiplayerFiendsTests.TheDesktopModsOwnMessagesReadAndWriteByteForByte
results() { # NAME=RESULT[:WHY]...: a results file in which every other test passed
    local name one result why
    echo '<test-run>'
    for name in "${all[@]}" "$recording"; do
        result=Passed why=''
        for one in "$@"; do
            [[ ${one%%=*} == "$name" ]] || continue
            result=${one#*=}; [[ $result != *:* ]] || { why=${result#*:}; result=${result%%:*}; }
        done
        [[ $result != gone ]] || continue
        echo "<test-case fullname=\"FFXU.Tests.$name\" result=\"$result\"><reason><message>$why</message></reason></test-case>"
    done
    echo '</test-run>'
}
results > "$t/r.xml"
gives 0 "13 passed, 0 failed, 0 skipped" "$v" --judge "$t/r.xml" --require-all
results MultiplayerMarksTests.TheSharedMarkVectorsDecode=Skipped:unset > "$t/r.xml"
gives 0 "Skipped: FFXU.Tests.MultiplayerMarksTests.TheSharedMarkVectorsDecode: unset" "$v" --judge "$t/r.xml"
gives 1 "FAIL: no test of FFXU_TEST_MAPMARK_VECTORS ran" "$v" --judge "$t/r.xml" --require-all
results MultiplayerMarksTests.TheSharedMarkVectorsDecode=gone > "$t/r.xml"
gives 1 "FAIL: no test of FFXU_TEST_MAPMARK_VECTORS ran" "$v" --judge "$t/r.xml" --require-all
results "$recording"="Skipped:FFXU_TEST_FIENDS_RECORDING is unset" > "$t/r.xml"
gives 0 "1 skipped" "$v" --judge "$t/r.xml" --require-all
results "$recording"="Skipped:another reason" > "$t/r.xml"
gives 1 "ByteForByte was skipped" "$v" --judge "$t/r.xml" --require-all
for result in Failed Inconclusive; do
    results MultiplayerChatTests.TheRelaysTextPolicyIsOurs="$result:a byte" > "$t/r.xml"
    gives 1 "$result: FFXU.Tests.MultiplayerChatTests.TheRelaysTextPolicyIsOurs: a byte" "$v" --judge "$t/r.xml"
done
echo '<test-run></test-run>' > "$t/r.xml"
gives 1 "the filter found no test" "$v" --judge "$t/r.xml"
echo '<test-run>' > "$t/r.xml"
gives 1 "no whole EditMode results" "$v" --judge "$t/r.xml"
gives 1 "no whole EditMode results" "$v" --judge "$t/none.xml"

# every pattern of the gate still names a test of this checkout
tests=$here/../../unity/FFXUnity/Assets/FFXU/Tests/EditMode
while IFS= read -r read; do
    name=${read#*=}; class=${name%%'[.]'*}; method=${name#*'[.]'}
    if [[ -n $class ]]; then in=("$tests/$class.cs"); else in=("$tests"/M*Tests.cs); fi
    grep -qE "public [A-Za-z<>]+ ${method:-[A-Z]}" "${in[@]}" || bad "no test is called $name (${read%%=*})"
    passed=$((passed + 1))
done < <(sed -nE "s/^    '(FFXU_[A-Z_]+=.*)'$/\1/p" "$v")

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
gives 2 "--center is x,y,z" "${p[@]}" bot --server 127.0.0.1:4000 --center 1,2

line() { printf '{"type":"Relayed","from":%s,"channel":%s,"payload_hex":"01ff"%s}\n' "$1" "$2" "$3"; }
who='{"type":"RoomJoined","members":[{"id":5,"name":"PairA"},{"id":6,"name":"WebBot"}]}'
{ echo "$who"; for _ in 1 2 3; do line 5 1 ',"read":true'; done; line 6 6 ',"read":false'; line 5 240 ''; echo '{"type":"Rel'; } > "$t/bot.jsonl"
gives 0 "channel 240: the web client read 0, dropped 0, has no reader for 1" "${p[@]}" judge "$t/bot.jsonl" PairA
gives 1 "FAIL" "${p[@]}" judge "$t/bot.jsonl" Nobody
line 5 6 ',"read":false' >> "$t/bot.jsonl"
gives 1 "first dropped: 01ff" "${p[@]}" judge "$t/bot.jsonl" PairA
echo "PASS ($passed checks)"
