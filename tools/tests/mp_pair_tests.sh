#!/usr/bin/env bash
# Tests of tools/mp-pair.sh without a player, a box or a relay (lane B607): the port, the refusals, the mod's copy, the
# verdict from written logs, and whole runs over stand-ins (relay, bot, ssh, tools/xleft.sh) that check that nothing
# this script started outlives it. Each stand-in is a real process with its own PID.
#   tools/tests/mp_pair_tests.sh
set -euo pipefail
repo=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)
t=$(mktemp -d)
cleanup() { # a failed check may leave stand-ins: each by its PID
    local name pid
    [[ ! -e $t/remotes ]] || while read -r name pid; do ! alive "$pid" || kill -KILL "$pid"; done < "$t/remotes"
    rm -rf -- "$t"
}
trap cleanup EXIT
passed=0
ok() { passed=$((passed + 1)); }
bad() { printf 'FAIL: %s\n' "$*" >&2; exit 1; }
# shellcheck source=../mp-pair.sh
source "$repo/tools/mp-pair.sh"

# ---- the port -------------------------------------------------------------------------------------------------------
p=$(free_port)
[[ $p =~ ^[0-9]+$ ]] && (( p > 1023 && p < 65536 )) || bad "free_port gave '$p'"; ok
python3 -I -c 'import socket, sys; s = socket.socket(); s.bind(("127.0.0.1", int(sys.argv[1])))' "$p" || bad "port $p is not free"; ok

# ---- refusals: exit 2, before anything starts ------------------------------------------------------------------------
[[ $(relay_port ws://127.0.0.1:4000/ffxmp) == 4000 && $(relay_port tcp://127.0.0.1:33333) == 33333 ]] || bad "a loopback relay is refused"; ok
mkdir -p "$t/bin" "$t/player"
printf '#!/bin/sh\necho started >> "%s/started"\nexec sleep 300\n' "$t" > "$t/bin/ffx-multiplayer-server"
cp "$t/bin/ffx-multiplayer-server" "$t/bin/ffxmp-bot"; cp "$t/bin/ffxmp-bot" "$t/player/FFXUnity.x86_64"
chmod +x "$t"/bin/* "$t/player/FFXUnity.x86_64"
refused() { # WHAT IT SAYS, ARGS...
    local says=$1 status=0; shift
    FFXU_MP_BIN=$t/bin MP_PAIR_XLEFT=/bin/false "$repo/tools/mp-pair.sh" "$@" > "$t/out" 2>&1 || status=$?
    [[ $status == 2 ]] || bad "$* gave $status, not 2: $(cat "$t/out")"
    grep -qF -- "$says" "$t/out" || bad "$*: no '$says' in: $(cat "$t/out")"
    ok
}
at=@ # apart: the privacy check takes the address below for an e-mail one
for url in wss://relay.example/ffxmp ws://relay.example:80/ffxmp ws://10.0.0.2:4000/ffxmp ws://0.0.0.0:4000/ffxmp \
    "ws://127.0.0.1:4000${at}relay.example/ffxmp" ws://127.0.0.1.relay.example:4000/ffxmp ws://localhost:4000/ffxmp \
    127.0.0.1:4000 ws://127.0.0.1/ffxmp ws://127.0.0.1:70000/ffxmp "ws://127.0.0.1:4000/a b" "ws://127.0.0.1:4000/';id;'"; do
    refused "a relay on this machine only" --bot --player "$t/player" --relay "$url"
done
refused "Runs the bundled multiplayer mod"
refused "Runs the bundled multiplayer mod" --bot --what
refused "one of --bot, --two, --coop and --fiends" --bot --two
refused "one of --bot, --two, --coop and --fiends" --coop --fiends
refused "--room is wander, coop or fiends" --bot --room hunt
refused "--room goes with --bot" --coop --room fiends
refused "--duel goes with --two, and with --bot" --coop --duel
refused "--duel and --room coop are two runs" --bot --room coop --duel
refused "needs a value" --bot --relay
refused "developer save" --bot --devsave 0
refused "--host is" --bot --host relay.example
refused "no player at" --bot --player "$t/none"
refused "no mod at" --bot --player "$t/player" --mod "$t/none"
status=0; env -u FFXU_MP_BIN -u FFXU_TEST_RELAY_BIN "$repo/tools/mp-pair.sh" --bot > "$t/out" 2>&1 || status=$?
[[ $status == 2 ]] && grep -q FFXU_MP_BIN "$t/out" || bad "no FFXU_MP_BIN: $status"; ok
[[ ! -e $t/started ]] || bad "a refused run started something"; ok

# ---- the mod's copy --------------------------------------------------------------------------------------------------
src=$repo/unity/FFXUnity/Assets/StreamingAssets/mods/multiplayer
before=$(find "$src" -type f -exec sha256sum {} + | sort)
prepare_mod "$src" "$t/mods/multiplayer" PairB join QWER
[[ $before == "$(find "$src" -type f -exec sha256sum {} + | sort)" ]] || bad "the checkout's mod changed"; ok
grep -q '^enabled = false' "$src/mod.toml" && grep -q '^enabled = true' "$t/mods/multiplayer/mod.toml" || bad "the copy is not on"; ok
grep -qF 'NAME, ROLE, CODE = "PairB", "join", "QWER"' "$t/mods/multiplayer/main.lua" || bad "no driver in the copy"; ok
grep -qx 'local KIND = 4' "$t/mods/multiplayer/main.lua" || bad "a room is a Wander one unless said"; ok
prepare_mod "$src" "$t/mods/multiplayer" PairA create '' "$(kind_of fiends)"
grep -qx 'local KIND = 2' "$t/mods/multiplayer/main.lua" || bad "no Fiend Master room"; ok
[[ $(ls "$t/mods") == multiplayer ]] || bad "a copy of another mod hides the bundled one: $(ls "$t/mods")"; ok
grep -q '^enabled = true' "$(dirname "$src")/smart-autobattle/mod.toml" || bad "the auto-battle mod is not on, as players have it"; ok
[[ $(kind_of bot) == 4 && $(kind_of two) == 4 && $(kind_of coop) == 1 ]] || bad "the modes' numbers"; ok
for f in "$t"/mods/multiplayer/main.lua "$t"/mods/multiplayer/lib/*.lua; do
    n=$(head -n 1 "$f" | grep -cF 'local ffxu = require("lib.pair")' || true)
    if [[ $f == */pair.lua ]]; then [[ $n == 0 ]] || bad "pair.lua requires itself"
    else [[ $n == 1 ]] || bad "$f does not go through lib.pair"; fi
done; ok
for lua in luajit luac; do # whichever is here reads the copy
    command -v "$lua" > /dev/null || continue
    for f in "$t"/mods/multiplayer/main.lua "$t"/mods/multiplayer/lib/*.lua; do
        if [[ $lua == luajit ]]; then luajit -bl "$f" > /dev/null; else luac -p "$f"; fi || bad "$f does not read"
    done; ok; break
done
mkdir -p "$t/plain"; echo 'x = 1' > "$t/plain/a.lua"
if draws_figures "$t/plain"; then bad "figures where there are none"; fi; ok
echo 'avatars.new(room, ffxu.field.figure)' > "$t/plain/a.lua"
draws_figures "$t/plain" || bad "figures not seen"; ok

# ---- the verdict -----------------------------------------------------------------------------------------------------
pose() { # ROOM CAPS CAPS2: a whole Pose in hex
    python3 -I -c 'import struct, sys
r, a, b = map(int, sys.argv[1:])
print(struct.pack("<BIH5fBBHfBBHB", 1, 7, r, 1, 2, 3, 0, 0, 0, 0, 0, -1, a, 255, 0, b).hex())' "$@"
}
say() { printf '[mod multiplayer] PAIR %s\n' "$@"; }
canned() { # DIR: a good --bot run. ffxmp-bot's Poses name no model, so there is no figure of it
    rm -rf -- "$1"; mkdir -p "$1"
    say 'at room=133 x=1.00 y=2.00 z=3.00' connected 'in code=ABCD mode=4' 'with PairA,PairBot' \
        'seen name=PairBot model=0 poses=3' > "$1/A.mod.log"
    {
        echo '{"type":"RoomJoined","code":"ABCD","members":[{"id":1,"name":"PairA"},{"id":2,"name":"PairBot"}],"mode":4}'
        for _ in 1 2 3; do echo '{"type":"Relayed","channel":1,"from":1,"payload_hex":"'"$(pose 133 70 64)"'"}'; done
        printf '{"type":"Rel' # the line being written
    } > "$1/bot.jsonl"
}
judged() { # EXIT, THE LAST LINE'S START, MODE DIR FIGURES [DUELS]
    local want=$1 says=$2 status=0; shift 2
    verdict "$@" > "$t/out" || status=$?
    [[ $status == "$want" && $(tail -n 1 "$t/out") == "$says"* ]] || bad "wanted $want '$says', got $status: $(cat "$t/out")"
    ok
}
dir=$t; now=$(part_of A) && [[ -z $now ]] || bad "a player without a log is in a part of a duel: $now"; ok
printf '[mod multiplayer] PAIR duel is %s\n' free draft > "$t/A.mod.log"; [[ $(part_of A) == draft ]] || bad "the part is $(part_of A)"; ok
rm "$t/A.mod.log"; unset dir
d=$t/logs
canned "$d"; judged 0 'PASS' bot "$d" yes
[[ $(tail -n 1 "$t/out") == PASS ]] || bad "a whole PASS says more: $(cat "$t/out")"; ok
if grep -q 'figure' "$t/out"; then bad "a figure is asked for of a bot without a model: $(cat "$t/out")"; fi; ok
sed -i '/ seen /d' "$d/A.mod.log"; judged 1 'FAIL: first missing step: PairA sees PairBot and reads its Poses' bot "$d" yes
judged 0 'PASS (without figures' bot "$d" no
canned "$d"; sed -i 's/ model=0 / model=2 /' "$d/A.mod.log" # the web client's bot names one: then its figure has to be there
judged 1 "FAIL: first missing step: PairA shows PairBot's figure" bot "$d" yes
say 'figure refused: model not supported yet' >> "$d/A.mod.log"
judged 1 "FAIL: first missing step: PairA shows PairBot's figure (figure refused: model not supported yet)" bot "$d" yes
say 'figure shown name=PairBot model=2 poses=3' >> "$d/A.mod.log"; judged 0 PASS bot "$d" yes
grep -qx "ok: PairA shows PairBot's figure (model=2 poses=3)" "$t/out" || bad "the figure is not in the verdict: $(cat "$t/out")"; ok
canned "$d"; echo '{"type":"Relayed","channel":1,"from":1,"payload_hex":"'"$(pose 133 2 64)"'"}' >> "$d/bot.jsonl"
sed -i 's/^{"type":"Rel{/{/' "$d/bot.jsonl"; judged 1 'FAIL: first missing step: the Poses claim what this FFXU can do (caps 0x02, caps2 0x40)' bot "$d" yes
canned "$d"; sed -i "s/$(pose 133 70 64)/$(pose 133 70 96)/" "$d/bot.jsonl"; judged 0 PASS bot "$d" yes
# too little, no duels, duels without the parity rules, duels switched off, blitzball duels, and in a Wander room fiend seats
for claims in '0 0' '0 64' '6 64' '64 64' '70 0' '198 64' '70 65' '70 66' '70 80' '70 97'; do
    canned "$d"; sed -i "s/$(pose 133 70 64)/$(pose 133 $claims)/" "$d/bot.jsonl"; judged 1 'FAIL: first missing step: the Poses claim' bot "$d" yes
done
canned "$d"; sed -i "s/$(pose 133 70 64)/$(pose 9 70 64)/" "$d/bot.jsonl"; judged 1 'FAIL: first missing step: the Poses name the room' bot "$d" yes
canned "$d"; sed -i "s/$(pose 133 70 64)/0102/" "$d/bot.jsonl"; judged 1 "FAIL: first missing step: PairA's Poses reach PairBot (0 whole, 3 not)" bot "$d" yes
canned "$d"; sed -i 's/"from":1/"from":2/' "$d/bot.jsonl"; judged 1 "FAIL: first missing step: PairA's Poses reach" bot "$d" yes
canned "$d"; rm "$d/bot.jsonl"; judged 1 'FAIL: first missing step: PairBot joined' bot "$d" yes
canned "$d"; sed -i 's/mode=4/mode=1/' "$d/A.mod.log"; judged 1 'FAIL: first missing step: PairA is in a Wander room' bot "$d" yes
rm -r "$d"; mkdir "$d"; judged 1 'FAIL: first missing step: PairA is in the field' bot "$d" yes
mixed() { # KIND: one player, and a bot of another client that plays its part of the shared battle
    canned "$d"
    sed -i "s/mode=4/mode=$1/; s/model=0/model=2/" "$d/A.mod.log"
    say 'figure shown name=PairBot model=2 poses=3' 'armed host' 'begins 00080000' "played PairBot's command turn=2 actor=1" >> "$d/A.mod.log"
    {
        echo '[mod smart-autobattle] loaded Smarter Autobattle 1.5.0 (mod API 55)'
        echo '[mod smart-autobattle] paused: battles are shared with other players'
        echo "[mod multiplayer] this game's battles are shared by rules 0x83"
        echo '[mod multiplayer] battle 00010001: over (1) after 9 turns, 0 hashes compared, 0 equal, save 0000beef'
    } >> "$d/A.mod.log"
    {
        echo '{"type":"RoomJoined","code":"ABCD","members":[{"id":1,"name":"PairA"},{"id":2,"name":"PairBot"}],"mode":'"$1"'}'
        for at in 1000 2000 13000; do echo '{"type":"Relayed","channel":1,"from":1,"server_ms":'$at',"payload_hex":"'"$(pose 133 70 80)"'"}'; done
        echo '{"event":"start","battle":65537,"label":524288,"rules":131,"flags":0,"mine":[1,3,5]}'
        echo '{"event":"go","battle":65537}'
        echo '{"event":"end","battle":65537,"result":1,"hash":48879,"hashes":9,"commands":4,"untaken":0,"seats":0,"dropped":0}'
    } > "$d/bot.jsonl"
}
mixed 1; judged 0 PASS bot-coop "$d" yes
judged 1 'FAIL: first missing step: PairA is in a Fiend Master room' bot-fiends "$d" yes
mixed 2; judged 0 PASS bot-fiends "$d" yes
missing() { # THE STEP, FILE, SED: a good mixed run with that changed
    mixed 1; sed -i "$3" "$d/$2"; judged 1 "FAIL: first missing step: $1" bot-coop "$d" yes
}
missing 'the Poses claim what this FFXU can do (caps 0x46, caps2 0x40)' bot.jsonl "s/$(pose 133 70 80)/$(pose 133 70 64)/"
missing 'PairA may share battles' A.mod.log /armed/d
missing 'by the rules that both know (0x03)' A.mod.log 's/rules 0x83/rules 0x03/'
missing "PairA's Smarter Autobattle stepped aside" A.mod.log /paused:/d
missing 'PairA began a battle' A.mod.log /begins/d
missing 'PairBot read its Start' bot.jsonl '/"start"/d'
missing 'PairBot read its Start' bot.jsonl 's/"mine":\[1,3,5\]/"mine":[]/'
missing 'PairBot was ready and heard Go' bot.jsonl '/"go"/d'
missing "PairA's game played PairBot's commands (0 turns" A.mod.log "/ played PairBot/d"
missing "PairA's game played PairBot's commands (1 turns, 1 of" A.mod.log \
    '$a [mod multiplayer] the command for turn 2 could not be played: the actor does not have it now'
missing 'PairA played the shared battle to its end' A.mod.log 's/over (1)/over (4)/'
missing "PairBot heard every turn's hash and the End" bot.jsonl '/"end"/d'
missing "PairBot heard every turn's hash and the End (8 hashes" bot.jsonl 's/"hashes":9/"hashes":8/'
missing "PairBot heard every turn's hash and the End" bot.jsonl 's/48879/48880/'
missing 'nobody was played for or dropped out (1, 0)' bot.jsonl 's/"seats":0/"seats":1/'
missing "PairBot's own rules took every command of PairA's (1 of 4 not)" bot.jsonl 's/"untaken":0/"untaken":1/'
missing 'both were in the room for over 10 s and are there still (2 s)' bot.jsonl 's/13000/3000/'
mixed 1; echo '{"type":"MemberLeft","id":1,"reason":0}' >> "$d/bot.jsonl"
judged 1 'FAIL: first missing step: both were in the room for over 10 s and are there still (12 s, MemberLeft)' bot-coop "$d" yes

canned "$d"; if mod_stopped "$d"; then bad "a good log reads as a stopped mod"; fi; ok
echo '[mod multiplayer] frame: multiplayer/lib/pose.lua:(78,2-73): attempt to index a nil value' >> "$d/A.mod.log"
[[ $(mod_stopped "$d") == 'the mod stopped: frame: multiplayer/lib/pose.lua:(78'* ]] || bad "a Lua error is not seen"; ok
if bot_refused "$d"; then bad "a good bot reads as refused"; fi; ok
echo '{"type":"Error","code":12,"code_name":"not_allowed","message":"room ABCD needs more"}' > "$d/bot.jsonl"
[[ $(bot_refused "$d") == 'the relay refused the bot: room ABCD needs more' ]] || bad "a refused bot is not seen: $(bot_refused "$d")"; ok
rm -r "$d"; mkdir "$d"
two() {
    say 'at room=133 x=1 y=2 z=3' connected 'in code=ABCD mode=4' 'with PairA,PairB' 'figure shown name=PairB model=2 poses=3' > "$d/A.mod.log"
    say 'at room=133 x=1 y=2 z=3' connected 'in code=ABCD mode=4' 'with PairA,PairB' 'figure shown name=PairA model=1 poses=3' > "$d/B.mod.log"
}
two; judged 0 PASS two "$d" yes
sed -i /figure/d "$d/B.mod.log"; judged 1 "FAIL: first missing step: PairB shows PairA's figure" two "$d" yes
two; sed -i 's/ABCD/WXYZ/' "$d/B.mod.log"; judged 1 'FAIL: first missing step: both are in one room' two "$d" yes
two; rm "$d/B.mod.log"; judged 1 'FAIL: first missing step: PairB is in the field' two "$d" yes
shared() { # KIND: two players and one shared battle
    two; sed -i "s/mode=4/mode=$1/" "$d/A.mod.log" "$d/B.mod.log"
    say 'armed host' 'no battle yet: a menu is open' 'begins 00080000' >> "$d/A.mod.log"; say 'armed guest' >> "$d/B.mod.log"
    { # the same lines in both logs
        echo '[mod smart-autobattle] loaded Smarter Autobattle 1.5.0 (mod API 55)'
        echo '[mod smart-autobattle] paused: battles are shared with other players'
        echo '[mod multiplayer] battle 00010001: over (1) after 9 turns, 9 hashes compared, 9 equal'
    } | tee -a "$d/A.mod.log" >> "$d/B.mod.log"
}
shared 1; judged 0 PASS coop "$d" yes
judged 1 'FAIL: first missing step: PairA is in a Fiend Master room' fiends "$d" yes
shared 2; judged 0 PASS fiends "$d" yes
shared 1; sed -i /begins/d "$d/A.mod.log"; judged 1 'FAIL: first missing step: PairA began a battle (a menu is open)' coop "$d" yes
shared 1; sed -i /armed/d "$d/B.mod.log"; judged 1 'FAIL: first missing step: PairB may share battles' coop "$d" yes
shared 1; sed -i /over/d "$d/B.mod.log"; judged 1 'FAIL: first missing step: PairB played the shared battle to its end' coop "$d" yes
shared 1; sed -i 's/over (1)/over (4)/' "$d/A.mod.log"; judged 1 'FAIL: first missing step: PairA played the shared battle to its end' coop "$d" yes
shared 1; sed -i 's/9 equal/8 equal/' "$d/B.mod.log"; judged 1 "FAIL: first missing step: PairB's game was the other's at every turn" coop "$d" yes
shared 1; sed -i 's/9 hashes compared, 9 equal/0 hashes compared, 0 equal/' "$d/B.mod.log"; judged 1 "FAIL: first missing step: PairB's game was" coop "$d" yes
shared 1; echo '[mod multiplayer] battle 00010001: DESYNC at turn 3 with PairB' >> "$d/A.mod.log"
judged 1 "FAIL: first missing step: PairA's game was the other's at every turn (battle 00010001: DESYNC at turn 3" coop "$d" yes
shared 1; sed -i /paused:/d "$d/B.mod.log"; judged 1 "FAIL: first missing step: PairB's Smarter Autobattle stepped aside" coop "$d" yes
shared 1; sed -i 's/loaded Smarter.*/took too long and was stopped; see Mods › Logs (loading: over its 100 ms budget)/; /paused:/d' "$d/A.mod.log"
judged 0 'PASS (Smarter Autobattle did not run for PairA: whether it steps aside was not tried)' coop "$d" yes
if mod_stopped "$d"; then bad "the auto-battle mod's stop reads as the multiplayer mod's"; fi; ok
# only that stop is excused: PairB's error beside it is not, nor is any other way not to load
at_load='s/loaded Smarter.*/loading: smart-autobattle\/main.lua:(49,17-44): attempt to call a nil value/; /paused:/d'
sed -i "$at_load" "$d/B.mod.log"
judged 1 "FAIL: first missing step: PairB's Smarter Autobattle loaded (loading: smart-autobattle/main.lua:(49,17-44): attempt" coop "$d" yes
shared 1; sed -i "$at_load" "$d/A.mod.log"
judged 1 "FAIL: first missing step: PairA's Smarter Autobattle loaded (loading: smart-autobattle/main.lua:(49,17-44): attempt" coop "$d" yes
shared 1; sed -i 's/loaded Smarter.*/mod.toml: line 3: expected a value/; /paused:/d' "$d/A.mod.log"
judged 1 "FAIL: first missing step: PairA's Smarter Autobattle loaded (mod.toml: line 3: expected a value)" coop "$d" yes
shared 2; sed -i '/smart-autobattle/d' "$d/A.mod.log" "$d/B.mod.log"
judged 1 "FAIL: first missing step: PairA's Smarter Autobattle loaded (no line of it in the log)" fiends "$d" yes
shared 2; sed -i '/smart-autobattle/d' "$d/B.mod.log"
judged 1 "FAIL: first missing step: PairB's Smarter Autobattle loaded (no line of it in the log)" fiends "$d" yes
for line in 'autobattle_changed: smart-autobattle/lib/ui.lua:(78,2-73): attempt to index a nil value' \
    "menu action 'sab-ctrl-run:pause': smart-autobattle/main.lua:(740,2-9): attempt to call a nil value" \
    'took too long and was stopped; see Mods › Logs (update: over its 5 ms budget)' \
    'update: more than 64 UI calls this frame (its UI budget)' 'task: NullReferenceException: Object reference not set'; do
    shared 1; echo "[mod smart-autobattle] $line" >> "$d/B.mod.log" # it stepped aside, and stopped after that
    judged 1 "FAIL: first missing step: PairB's Smarter Autobattle ran on after it stepped aside ($line)" coop "$d" yes
    sed -i /paused:/d "$d/B.mod.log"; judged 1 "FAIL: first missing step: PairB's Smarter Autobattle stepped aside ($line)" coop "$d" yes
done
shared 1; echo '[mod smart-autobattle] on again: battles are not shared any more' >> "$d/A.mod.log"; judged 0 PASS coop "$d" yes
[[ $(tail -n 1 "$t/out") == PASS ]] || bad "a line after the step aside reads as a stop: $(cat "$t/out")"; ok
shared 1; sed -i 's/battle 00010001/battle 00010002/' "$d/B.mod.log"; judged 1 'FAIL: first missing step: both played the same battle' coop "$d" yes

# ---- the verdict on duels --------------------------------------------------------------------------------------------
fights() { # OTHER RULES TURNS HASHES RESULT: two duels in a player's log; of the second the rules, and of the first the rest
    local n=0 battle rules turns hashes result
    while read -r battle rules turns hashes result; do
        n=$((n + 1))
        printf '[mod multiplayer] duel %s: %s\n' "$battle" "we fight $1 for duel 0${battle:1:3}0c0d, rules $rules, bracket 50" "$battle" loaded "$battle" Go \
            "$battle" "decided on turn $((turns - 1)): $result" "$battle" "over (victory) after $turns turns, $hashes hashes compared, $hashes equal" \
            "$battle" 'our own save is back (win)'
        say "duel home $n save intact (3900 bytes looked at)"
    done <<< "00010001 0xa3 $3 $4 $5
00020002 $2 5 $(( $4 ? 5 : 0 )) b_forfeits"
}
duelling() { # two players, and both their duels
    two; fights PairB 0xa3 37 37 a_wins >> "$d/A.mod.log"; fights PairA 0xa3 37 37 a_wins >> "$d/B.mod.log"
}
duel_lacks() { # THE STEP, FILE, SED: both good duels with that changed
    duelling; sed -i "$3" "$d/$2"; judged 1 "FAIL: first missing step: $1" two "$d" yes yes
}
duelling; judged 0 PASS two "$d" yes yes
grep -qx "ok: PairB's first duel was the other's at every turn (37 hashes compared, 37 equal)" "$t/out" || bad "the hashes are not in the verdict: $(cat "$t/out")"; ok
grep -qx 'ok: both say the same of both duels (a_wins, b_forfeits)' "$t/out" || bad "the results are not in the verdict: $(cat "$t/out")"; ok
two; judged 0 PASS two "$d" yes no # (no duels were asked for, and none is missing)
judged 1 "FAIL: first missing step: PairA's first duel has its battle" two "$d" yes yes
duel_lacks "PairA's second duel has its battle" A.mod.log '/duel 00020002: we fight/d'
duel_lacks "PairB's first duel has its battle" B.mod.log '/: we fight/d'
duel_lacks "PairA's first duel began with one Go" A.mod.log '/duel 00010001: Go$/d'
duel_lacks "PairB's second duel began with one Go" B.mod.log 's/duel 00020002: Go$/duel 00020002: Go, but no battle waits/'
duel_lacks "PairA's first duel is decided" A.mod.log '/duel 00010001: decided/d'
duel_lacks "PairB's first duel was played to its end" B.mod.log '/duel 00010001: over/d'
duel_lacks "PairA's first duel was the other's at every turn (37 hashes compared, 36 equal)" A.mod.log 's/37 equal/36 equal/'
duel_lacks "PairA's first duel was the other's at every turn (20 hashes compared, 20 equal)" A.mod.log 's/37 hashes compared, 37 equal/20 hashes compared, 20 equal/'
duel_lacks "PairB's second duel was the other's at every turn (0 hashes compared, 0 equal)" B.mod.log 's/5 hashes compared, 5 equal/0 hashes compared, 0 equal/'
duel_lacks "PairB's first duel was the other's at every turn (DESYNC at turn 3 with PairA)" B.mod.log '$a [mod multiplayer] duel 00010001: DESYNC at turn 3 with PairA'
duel_lacks "PairA's first duel left the own save as it was (duel home 1 save differs)" A.mod.log 's/home 1 save intact/home 1 save differs/'
duel_lacks "PairB's second duel left the own save as it was" B.mod.log '/home 2 save/d'
duel_lacks 'both say the same of both duels (a_wins, b_forfeits)' B.mod.log 's/: a_wins/: b_wins/'
duel_lacks 'both say the same of both duels' B.mod.log 's/duel 00020002/duel 00020003/'
duelling; sed -i 's/: b_forfeits/: a_wins/' "$d/A.mod.log" "$d/B.mod.log"
judged 1 'FAIL: first missing step: PairA gave the second one up' two "$d" yes yes
web_duels() { # one player, and the web client's bot: it judges each Start, and has no game, so there are no hashes
    canned "$d"; fights PairBot 0x23 7 0 b_forfeits >> "$d/A.mod.log"
    {
        echo '{"event":"start","whose":"theirs","battle":65537,"rules":163,"bytes":7703,"problem":null}'
        echo '{"event":"start","whose":"ours","battle":131074,"rules":35,"bytes":7974,"problem":null}'
    } >> "$d/bot.jsonl"
    sed -i 's/^{"type":"Rel{/{/' "$d/bot.jsonl"
}
web_lacks() { # THE STEP, FILE, SED
    web_duels; sed -i "$3" "$d/$2"; judged 1 "FAIL: first missing step: $1" bot "$d" yes yes
}
web_duels; judged 0 PASS bot "$d" yes yes
grep -qx "ok: the web client agrees with the second duel's Start, PairBot's (7974 bytes, rules 0x23, battle 00020002)" "$t/out" \
    || bad "the web client's word is not in the verdict: $(cat "$t/out")"; ok
if grep -q 'at every turn' "$t/out"; then bad "hashes are asked for of a bot without a game: $(cat "$t/out")"; fi; ok
web_lacks "PairA's second duel began with one Go" A.mod.log '/duel 00020002: Go$/d'
web_lacks "the web client agrees with the first duel's Start, PairA's (seats)" bot.jsonl '/"theirs"/s/"problem":null/"problem":"seats"/'
web_lacks "the web client agrees with the second duel's Start, PairBot's" bot.jsonl '/"ours"/d'
web_lacks 'both ended as the players left them (a_wins, b_forfeits)' A.mod.log 's/duel 00010001: decided on turn 6: b_forfeits/duel 00010001: decided on turn 6: a_wins/'

# ---- whole runs over stand-ins ---------------------------------------------------------------------------------------
mkdir -p "$t/path" "$t/box"
cat > "$t/bin/ffx-multiplayer-server" <<'EOF'
#!/usr/bin/env python3
import socket, sys
host, port = sys.argv[sys.argv.index("--bind") + 1].split(":")
s = socket.create_server((host, int(port)))
while True: s.accept()[0].close()
EOF
cat > "$t/bin/ffxmp-bot" <<'EOF'
#!/usr/bin/env bash
cat "$STUB/bot.jsonl"
exec sleep 300
EOF
# ssh HOST COMMAND: here. A tunnel (-N -R) is a listener on the port it was asked for.
cat > "$t/path/ssh" <<'EOF'
#!/usr/bin/env bash
listen=''
while [[ $1 == -* ]]; do
    case $1 in -o) shift ;; -R) shift; listen=$1 ;; esac
    shift
done
shift
[[ -z $listen ]] || exec python3 -I -c 'import socket, sys
s = socket.create_server(("127.0.0.1", int(sys.argv[1].split(":")[1])))
while True: s.accept()[0].close()' "$listen"
exec bash -c "$*"
EOF
# python3 itself. With STUB_TERM the run gets its TERM while the verdict is being written, not now and then but each time.
cat > "$t/path/python3" <<'EOF'
#!/usr/bin/env bash
[[ -z ${STUB_TERM:-} || "${1:-} ${2:-} ${3:-}" != '-I - bot' ]] || kill -TERM "$PPID"
exec "$STUB_PYTHON" "$@"
EOF
# tools/xleft.sh: `run` is three processes, as in a real run. This launcher waits on its ssh client; the box's side is in
# a session of its own, so it outlives both; it makes the run folder STUB_LATE seconds late, then starts the player, which
# ends when it is asked to quit (not with STUB_DEAF). With STUB_BUSY the box never has a slot. All PIDs go to `remotes`.
cat > "$t/xleft" <<'EOF'
#!/usr/bin/env bash
shift 2
case $1 in
    dir) echo "box:$STUB/box" ;;
    run)
        printf '%s\n' "$@" > "$STUB/args"
        ls "$(sed -n 's/^--mods-dir=//p' "$STUB/args")" >> "$STUB/sent" # the mods this player is given
        name=A; [[ $* == */B\ * ]] && name=B
        setsid "$STUB/remote" "$STUB/box" "$name" "$(date +%Y%m%d-%H%M%S)-$$" < /dev/null &
        echo "box-$name $!" >> "$STUB/remotes"
        tail --pid=$! -f /dev/null &
        echo "ssh-$name $!" >> "$STUB/remotes"
        wait $! ;;
esac
EOF
cat > "$t/remote" <<'EOF'
#!/usr/bin/env bash
while [[ -n ${STUB_BUSY:-} ]]; do echo 'Waiting for a headless slot (3 players already running on the box)...' >&2; sleep 0.5; done
sleep "${STUB_LATE:-0}"
run=$1/.scratch/$3
mkdir -p "$run/data/lua-eval"
cat "$STUB/$2.log" > "$run/player.log"
(exec -a "$1/player/FFXUnity.x86_64" bash -c 'req=$1/data/lua-eval/req.json
    until [[ -z ${STUB_DEAF:-} && -e $req ]] && grep -q "\"cmd\":\"quit\"" "$req"; do
        [[ -n ${STUB_DEAF:-} ]] || ! grep -qs ffxu.dev.tap "$req" || rm -f "$req" # Confirm: taken, and the game goes on
        sleep 0.2
    done
    cp "$req" "$STUB/quit-$2"' _ "$run" "$2" "--data-dir=$run/data") &
echo "game-$2 $!" >> "$STUB/remotes"
wait $!
EOF
chmod +x "$t"/bin/* "$t"/path/* "$t/xleft" "$t/remote"
export STUB=$t STUB_PYTHON; STUB_PYTHON=$(command -v python3)
canned "$d"; cp "$d/bot.jsonl" "$t/bot.jsonl"; cp "$d/A.mod.log" "$t/A.log"
begin() { # MODE: starts a run in the background; $run is its PID, $out its output
    rm -f "$t"/quit-*; : > "$t/out"; : > "$t/remotes"
    PATH=$t/path:$PATH FFXU_MP_BIN=$t/bin MP_PAIR_XLEFT=$t/xleft "$repo/tools/mp-pair.sh" "$@" \
        --no-sync --host x-left --timeout "${limit:-60}" > "$t/out" 2>&1 &
    run=$!
}
folder() { sed -n 's/.*, logs in //p' "$t/out"; }
until_pid() { # NAME: the PID the run wrote down for it
    local i p
    for i in $(seq 150); do
        p=$(sed -n "s/^$1 //p" "$(folder)/pids" 2>/dev/null || true)
        [[ -z $p ]] || { echo "$p"; return 0; }
        sleep 0.1
    done
    return 1
}
none_left() { # every PID the run wrote down is gone, and every one of the stand-in box; so are the mod's copies
    local name pid f; f=$(folder)
    [[ -s $f/pids ]] || bad "no PIDs in $f"
    while read -r name pid; do ! alive "$pid" || bad "$1: $name ($pid) still runs"; done < "$f/pids"
    sleep 0.5
    while read -r name pid; do
        if alive "$pid"; then kill -KILL "$pid"; bad "$1: $name ($pid) still runs on the box: $(cat "$t/out")"; fi
    done < "$t/remotes"
    [[ -z $(ls -d "$t"/box/.scratch/pair-* "$f"/*.mods 2>/dev/null) ]] || bad "$1: a copy of the mod stays"
    rm -rf -- "$f"
    ok
}
ended() { status=0; wait "$run" || status=$?; }

begin --bot; ended
[[ $status == 0 ]] && grep -qE '\] PASS' "$t/out" || bad "a good --bot run gave $status: $(cat "$t/out")"; ok
[[ -s $t/quit-A ]] || bad "the player was not asked to quit"; ok
grep -qx -- --allow-network-mods "$t/args" && grep -qE '^--net-relay=ws://127\.0\.0\.1:[0-9]+/ffxmp$' "$t/args" \
    && grep -qx -- --headless "$t/args" && grep -qx -- --devsave=7 "$t/args" || bad "the player's arguments: $(cat "$t/args")"; ok
none_left "a good run"

mixed 1; cp "$d/bot.jsonl" "$t/bot.jsonl"; cp "$d/A.mod.log" "$t/A.log"
begin --bot --room coop; ended
[[ $status == 0 ]] && grep -qE '\] PASS$' "$t/out" || bad "a good --bot --room coop run gave $status: $(cat "$t/out")"; ok
grep -q 'mp-pair --bot --room coop, logs in ' "$t/out" || bad "the room is not said: $(cat "$t/out")"; ok
none_left "a good mixed run"
canned "$d"; cp "$d/bot.jsonl" "$t/bot.jsonl"

two; cp "$d/A.mod.log" "$t/A.log"; cp "$d/B.mod.log" "$t/B.log"
begin --two; ended
[[ $status == 0 && -s $t/quit-A && -s $t/quit-B ]] || bad "a good --two run gave $status: $(cat "$t/out")"; ok
none_left "a good --two run"

for mode in coop fiends; do # nothing but the multiplayer mod is changed for these: the auto-battle mod is on, as players have it
    shared "$(kind_of "$mode")"; cp "$d/A.mod.log" "$t/A.log"; cp "$d/B.mod.log" "$t/B.log"
    rm -f "$t/sent"
    begin "--$mode"; ended
    [[ $status == 0 ]] && grep -qE '\] PASS$' "$t/out" || bad "a good --$mode run gave $status: $(cat "$t/out")"; ok
    [[ $(sort -u "$t/sent") == multiplayer ]] || bad "--$mode gave the players other mods too: $(cat "$t/sent")"; ok
    none_left "a good --$mode run"
done

: > "$t/A.log" # a player that never gets anywhere
begin --bot
victim=$(until_pid relay) && until_pid player-A > /dev/null || bad "the run did not start: $(cat "$t/out")"
kill -KILL "$victim"; ended
[[ $status == 1 ]] && grep -q 'the relay ended' "$t/out" && grep -q 'first missing step: PairA is in the field' "$t/out" \
    || bad "a killed relay gave $status: $(cat "$t/out")"; ok
none_left "after the relay was killed"

begin --bot
victim=$(until_pid player-A) || bad "the run did not start: $(cat "$t/out")"
kill -KILL "$victim"; ended
[[ $status == 1 ]] && grep -q "PairA's player ended" "$t/out" || bad "a killed player gave $status: $(cat "$t/out")"; ok
none_left "after the player was killed"

begin --bot
until_pid player-A > /dev/null || bad "the run did not start: $(cat "$t/out")"
kill -TERM "$run"; ended
[[ $status == 143 ]] || bad "TERM gave $status: $(cat "$t/out")"; ok
none_left "after TERM"

STUB_LATE=2 begin --bot # TERM before the box has made the run folder: the player starts after it
until_pid player-A > /dev/null || bad "the run did not start: $(cat "$t/out")"
kill -TERM "$run"; ended
[[ $status == 143 ]] || bad "an early TERM gave $status: $(cat "$t/out")"; ok
[[ -s $t/quit-A ]] || bad "a player whose folder came late was not asked to quit: $(cat "$t/out")"; ok
none_left "after an early TERM"

STUB_DEAF=1 MP_PAIR_QUIT_WAIT=2 begin --bot # a player that does not listen
until_pid player-A > /dev/null || bad "the run did not start: $(cat "$t/out")"
kill -TERM "$run"; ended
[[ $status == 143 ]] && grep -q 'did not quit when asked' "$t/out" || bad "a deaf player gave $status: $(cat "$t/out")"; ok
none_left "after TERM with a deaf player"

STUB_TERM=1 STUB_DEAF=1 MP_PAIR_QUIT_WAIT=2 begin --bot; ended # what is said then is no part of the verdict
[[ $status == 143 ]] && grep -q 'did not quit when asked' "$t/out" && grep -q '\] stopped: players' "$t/out" \
    || bad "TERM in the middle of the verdict gave $status: $(cat "$t/out")"; ok
f=$(folder); [[ -s $f/verdict.txt ]] && ! grep -qE 'did not quit|stopped: players' "$f/verdict.txt" || bad "the verdict holds what was said: $(cat "$f/verdict.txt")"; ok
none_left "after TERM in the middle of the verdict"

STUB_BUSY=1 MP_PAIR_QUIT_WAIT=2 limit=4 begin --bot; ended # no slot on the box: said at once, and in the reason
[[ $status == 1 && $(grep -c 'PairA waits on x-left: Waiting for a headless slot' "$t/out") == 1 ]] \
    && grep -q '4 s are over; PairA still waits on x-left: Waiting for a headless slot' "$t/out" || bad "a busy box gave $status: $(cat "$t/out")"; ok
none_left "after a wait for a slot"

# ---- what cannot be stopped is said ----------------------------------------------------------------------------------
stuck() { # WHAT THE BOX ANSWERS, WHAT THE OUTPUT SAYS
    local answer=$1
    (
        dir=$t/stuck; mkdir -p "$dir"
        signal_run() { printf '%s\n' "$answer"; }
        on() { :; }; rsync() { :; }
        quit_wait=1 term_wait=1
        host_of[A]=x-left remote_of[x-left]=/nowhere launcher[A]=999999999 from[A]=20260101-000000
        stop_all > "$t/out" 3>&1
        [[ -n $leaked ]] && grep -qF -- "$2" "$t/out"
    ) || bad "the box says '$1': $(cat "$t/out")"
    ok
}
stuck 'left 4711 4712' 'STILL RUNNING on x-left: PairA, pids 4711 4712'
stuck '' 'NOT CHECKED on x-left: PairA'

# ---- the box ---------------------------------------------------------------------------------------------------------
for row in '0 1 x-boss' '1 1 x-left' '1 2 x-boss' '2 2 x-left' '2 1 x-left'; do # FREE ON X-LEFT, PLAYERS, THE BOX
    read -r free want box <<< "$row"
    got=$(free_slots() { [[ $1 == x-left ]] && echo "$free"; }; host=auto; pick_host "$want")
    [[ $got == "$box" ]] || bad "$free free slots for $want players gave $got"; ok
done
[[ $(free_slots() { echo 0; }; host=x-left; pick_host 2) == x-left ]] || bad "--host x-left is not kept"; ok

echo "mp_pair_tests: $passed checks passed"
