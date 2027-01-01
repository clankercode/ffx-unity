#!/usr/bin/env bash
# Runs the bundled multiplayer mod live, against a relay on this machine, and ends with PASS or FAIL (lane B607).
#
#   FFXU_MP_BIN=DIR tools/mp-pair.sh --bot [options]    one player and ffxmp-bot, which walks a circle beside it
#   FFXU_MP_BIN=DIR tools/mp-pair.sh --two [options]    two players: the first makes a Wander room, the second joins it
#   FFXU_MP_BIN=DIR tools/mp-pair.sh --coop [options]   two players in a Co-op room, and one shared battle to its end
#   FFXU_MP_BIN=DIR tools/mp-pair.sh --fiends [options] the same in a Fiend Master room: the second player has the fiends
#   ... --bot --duel, --two --duel                      and then two duels, three against three (see below)
#
# With --duel PairA challenges the other, and after that duel the other challenges PairA, who gives that one up after a few
# turns. Both are fought on the Calm Lands duel ground with synced stats. It passes when both games said the same of how each
# ended, every hash they compared was equal, and each player's characters, gear and items were as before. The other of --bot
# has to be the web client (tools/tests/mp_cross_smoke.sh --with-ffxu --duel): it checks the Start and sends one, but plays no
# battle, so it gives the first one up. Take a --devsave with the whole party (109). --shot takes a picture in every part.
#
# A shared battle is begun by the first player's mod (ffxu.battle_sync.begin): a random battle of the nearest room that has
# any. Confirm is pressed in both games every 2 s, which picks the first command there is and ends the screens after the
# battle; who has not chosen after 5 s acts on instinct, and so do the second player's fiends. It passes when both games played
# it to its end and every hash they compared was equal. (The other bundled mods are as a player has them. Smarter Autobattle
# is on, and has to step aside by itself; where FFXU stopped it for its load budget, the PASS says that this was not tried.
# Any other reason not to load is a FAIL, and so is an error of it later on.)
#
#   --room coop|fiends          with --bot: a room of shared battles in place of a Wander one, and one battle to its end. The bot
#                               has to play its part: the web client's does (tools/tests/mp_cross_smoke.sh --with-ffxu)
#   --host auto|x-left|x-boss   where the players run (auto: x-left while it has a free hidden slot, else x-boss)
#   --player DIR                the player to sync (default: this checkout's .build/player/linux64)
#   --no-sync                   use the player that is on the box already
#   --mod DIR                   the mod to copy (default: this checkout's bundled mods/multiplayer)
#   --devsave N                 the developer save both start on (default 7)
#   --relay URL                 a relay that runs already: ws://127.0.0.1:PORT/ffxmp or tcp://127.0.0.1:PORT only
#   --timeout S                 the whole wait, boots included (default 900, with --duel 2400)
#   --shot                      a picture of each player's window at the end, into the run folder
#
# FFXU_MP_BIN is the folder with ffx-multiplayer-server and ffxmp-bot (or FFXU_TEST_RELAY_BIN names the server, and the
# bot is beside it). Nothing here ever reaches the public relay: the relay listens on 127.0.0.1, a player on another box
# gets to it through an ssh tunnel that listens on that box's 127.0.0.1, and any other address is refused.
# Players start through tools/xleft.sh only. The mod runs from a copy, switched on and with a driver at its end that
# calls what the window's buttons call; the checkout's own files are never changed.
# Exit: 0 PASS, 1 FAIL (the first missing step is named, or a player is left on its box), 2 wrong use. Logs: .scratch/mp-pair/runs/<stamp>/.
set -euo pipefail
root=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
xleft=${MP_PAIR_XLEFT:-$root/tools/xleft.sh} # another program in the tests only
quit_wait=${MP_PAIR_QUIT_WAIT:-30} term_wait=15 # seconds a player gets to quit when asked, and to go after a TERM
usage() { sed -n '2,38p' "${BASH_SOURCE[0]}" | sed 's/^# \{0,1\}//' >&2; exit 2; }
die() { printf 'mp-pair: %s\n' "$*" >&2; exit 2; }
# Goes to 3, the output main began with: a signal's trap runs with the redirection of what it broke into (the verdict's).
note() { printf '[%4ds] %s\n' "$SECONDS" "$*" | tee -a "$dir/steps.log" >&3; }

# ---- parts without a player ------------------------------------------------------------------------------------------

free_port() { python3 -I -c 'import socket; s = socket.socket(); s.bind(("127.0.0.1", 0)); print(s.getsockname()[1])'; }

# The port of a relay address on this machine, or a refusal. Only the literal 127.0.0.1: a name could lead anywhere.
relay_port() {
    [[ $1 =~ ^(ws|tcp)://127\.0\.0\.1:([1-9][0-9]{0,4})(/[A-Za-z0-9._/-]*)?$ ]] && (( BASH_REMATCH[2] < 65536 )) || return 1
    printf '%s\n' "${BASH_REMATCH[2]}"
}

alive() { [[ -n ${1:-} && -r /proc/$1/stat ]] && [[ $(sed 's/.*) //; s/ .*//' "/proc/$1/stat" 2>/dev/null) != [ZX] ]]; }

wait_port() { # PORT PID: until something listens there, while PID lives
    local i
    for i in $(seq 100); do
        alive "$2" || return 1
        python3 -I -c 'import socket, sys; socket.create_connection(("127.0.0.1", int(sys.argv[1])), 1).close()' "$1" 2>/dev/null && return 0
        sleep 0.1
    done
    return 1
}

end_pid() { # PID of a child of this script: TERM, then KILL after 5 s
    local i
    alive "$1" && kill -TERM "$1" 2>/dev/null || true
    for i in $(seq 50); do alive "$1" || break; sleep 0.1; done
    alive "$1" && kill -KILL "$1" 2>/dev/null || true
    wait "$1" 2>/dev/null || true
}

kind_of() { case $1 in coop) echo 1 ;; fiends) echo 2 ;; *) echo 4 ;; esac; } # the protocol's number of a room's mode

# Copies the mod to DST, switched on, with the watch on figures and the driver: SRC DST NAME create|join CODE [MODE [yes: duels]]
prepare_mod() {
    local src=$1 dst=$2 name=$3 role=$4 code=$5 kind=${6:-4} duels=${7:-no} f
    [[ -f $src/mod.toml && -f $src/main.lua ]] || { echo "no mod at $src" >&2; return 1; }
    rm -rf -- "$dst"; mkdir -p "$(dirname -- "$dst")"; cp -r -- "$src" "$dst"
    find "$dst" -name '*.meta' -delete
    sed -i 's/^enabled = false/enabled = true/' "$dst/mod.toml"
    grep -q '^enabled = true' "$dst/mod.toml" || { echo "mod.toml has no 'enabled = false' to switch" >&2; return 1; }
    mkdir -p "$dst/lib"
    for f in "$dst"/main.lua "$dst"/lib/*.lua; do
        [[ -f $f ]] && sed -i '1s/^/local ffxu = require("lib.pair") /' "$f" # on line 1: line numbers stay right
    done
    cat > "$dst/lib/pair.lua" <<'LUA'
-- tools/mp-pair.sh: ffxu as the mod sees it, with a count of the poses each figure took for the room we are in.
local real, figures = ffxu, {}
local seen = { pair_figures = figures }
if real.field and real.field.figure then
  local function figure(spec)
    local handle, why = real.field.figure(spec)
    if not handle then
      real.log("PAIR figure refused: " .. tostring(why))
      return handle, why
    end
    local f = { name = spec.name, model = spec.model, visible = spec.visible ~= false, poses = 0 }
    figures[#figures + 1] = f
    return {
      pose = function(_, p)
        local ok, no = handle:pose(p)
        if ok and f.visible and p.room == real.state.room.id then f.poses = f.poses + 1 end
        return ok, no
      end,
      set = function(_, s)
        local ok, no = handle:set(s)
        if ok then
          if s.visible ~= nil then f.visible = s.visible end
          f.name, f.model = s.name or f.name, s.model or f.model
        end
        return ok, no
      end,
      remove = function() f.visible = false return handle:remove() end,
    }
  end
  seen.field = setmetatable({ figure = figure }, { __index = real.field })
end
return setmetatable(seen, { __index = real })
LUA
    { printf '\ndo local NAME, ROLE, CODE = "%s", "%s", "%s"\nlocal KIND = %d\n' "$name" "$role" "$code" "$kind"; cat <<'LUA'; } >> "$dst/main.lua"
-- tools/mp-pair.sh's driver: calls what the window's buttons call, one step at a time, and says so in the log.
local step, since, notice, told, fight, looked, seen = 0, 0, nil, {}, nil, 0, {}
local function say(text) ffxu.log("PAIR " .. text) end
local function on_to(text) step, since = step + 1, 0 say(text) end
local decided = battle.decided
function battle.decided(self, b, turn, actor) -- (a menu point our game has come to that is another player's, and has its command)
  local who = b.seats:whose(actor)
  if who ~= room.me and who ~= 0 then say(string.format("played %s's command turn=%d actor=%d", b.names[who] or "?", turn, actor)) end
  return decided(self, b, turn, actor)
end
ffxu.on("frame", function()
  since = since + 1
  if app.notice ~= notice then
    notice = app.notice
    if notice then say("notice: " .. notice) end
  end
  if step == 0 then
    local me, place = ffxu.state.leader, ffxu.state.room
    if since > 120 and me and me.x and place then
      on_to(string.format("at room=%d x=%.2f y=%.2f z=%.2f", place.id, me.x, me.y, me.z))
      app.connect(NAME, ROLE == "create" and 0x4FC3F7FF or 0xFFB74DFF)
    end
  elseif step == 1 then
    if app.state() == "up" and since > 30 then on_to("connected") end
  elseif step == 2 then
    if room:joined() then on_to("in code=" .. room.code .. " mode=" .. room.mode)
    elseif since % 120 == 1 and not app.busy() then
      if ROLE ~= "create" then app.join(CODE, "")
      elseif KIND == 4 then app.create("mp-pair", "", 4, KIND)
      else -- what app.create sends, with the shortest turn there is
        ask({ type = "CreateRoom", name = Lobby.tagged("mp-pair"), password = "", mode = KIND, max_players = 4,
          settings = assert(Room.write_settings(nil, { take_turns = false, turn_timeout_s = 5 }, to_json)) }, "Making the room...")
      end
    end
  elseif step == 3 and #room:list() > 1 then
    local names = {}
    for _, m in ipairs(room:list()) do names[#names + 1] = m.name end
    on_to("with " .. table.concat(names, ","))
    if KIND == 2 and ROLE == "join" then app.want_fiends(true) end
  elseif step == 4 and KIND ~= 4 and battle.armed then on_to("armed " .. battle.armed)
  elseif step == 5 and ROLE == "create" and not fight then -- a random battle of the nearest room that has any, by its number
    local id = ffxu.state.map + (looked % 2 == 0 and looked / 2 or -(looked + 1) / 2)
    looked = looked + 1
    local zone = id >= 0 and ffxu.encounters.zone(id)
    for _, group in ipairs(zone and zone.groups or {}) do
      for _, f in ipairs(group.formations) do if not fight and group.rate > 0 and f.weight > 0 then fight = f.label end end
    end
    if fight then say(string.format("battle %08x is room %d's", fight, id)) end
  elseif step == 5 and ROLE == "create" and since > 900 and since % 120 == 0 then -- (the other's game is armed by then)
    local ok, why = ffxu.battle_sync.begin(fight)
    if ok then on_to(string.format("begins %08x", fight))
    elseif told.begin ~= why then told.begin = why say("no battle yet: " .. tostring(why)) end
  end
  for _, f in ipairs(ffxu.pair_figures) do
    if f.name and f.poses >= 3 and not told[f.name] then
      told[f.name] = true
      say("figure shown name=" .. f.name .. " model=" .. tostring(f.model) .. " poses=" .. f.poses)
    end
  end
  -- and whom the mod itself has beside us, figure or not: a member whose Poses name no model (0) is drawn as nobody
  for id, f in pairs(avatars and avatars.figures or {}) do
    local s, last = seen[id] or { poses = 0 }, avatars.last[id]
    seen[id] = s
    if f.visible and last ~= s.last then
      s.last, s.poses = last, s.poses + 1
      if s.poses == 3 then say("seen name=" .. f.name .. " model=" .. tostring(f.model) .. " poses=" .. s.poses) end
    end
  end
end)
end
LUA
    [[ $duels == yes ]] || return 0
    { printf '\ndo local FIRST = %s\n' "$([[ $role == create ]] && echo true || echo false)"; cat <<'LUA'; } >> "$dst/main.lua"
-- and its driver of two duels: what the buttons of lib/duel_ui.lua call, slowly enough to be seen. Who challenges picks 0 3 4 and the
-- other 1 2 5, if they can; the second duel is challenged by the other player, and FIRST gives it up.
local home, part, since, seq, tried, own, away, gave = 0, nil, 0, -1, 0, nil, false, false
local function say(text) ffxu.log("PAIR duel " .. text) end
-- our save, as far as a duel touches it: everybody's figures, abilities and gear, and the items
local function holdings(fight)
  local side, all = fight:side(), {}
  local pool = side.party().pool
  for from = 0, 6, 3 do
    local some = {}
    for chr = from, math.min(from + 2, 6) do if pool[chr] then some[#some + 1] = chr end end
    if some[1] then all[#all + 1] = side.team(some, 0) or "none" end
  end
  return table.concat(all) .. " gil " .. ffxu.state.gil
end
ffxu.on("frame", function()
  local now, flow, fight = ffxu.clock.ms(), extras.duels, extras.duel_fight
  if not (flow and fight and room:joined()) or #room:list() < 2 then return end
  if not lobby.open then lobby:toggle() end -- (the window of the duels is beside it)
  local b, duel = fight.on, flow.duel
  local is = b and (b.decided and "decided" or b.go and "fighting" or "loading") or duel and duel.phase or "free"
  if is ~= part then
    if is == "free" and away then
      away, home = false, home + 1
      local after = holdings(fight)
      fight:let_go()
      say("home " .. home .. " save " .. (after == own and "intact" or "differs") .. " (" .. #own .. " bytes looked at)")
    end
    part, since = is, now
    say("is " .. is)
  end
  if b then away = true end
  local waited = now - since
  if is == "free" and home < 2 and (home == 0) == FIRST and waited > 8000 and now - tried > 5000 then
    tried = now
    for _, id in ipairs(room.order) do
      if id ~= room.me then
        local bar = flow:bar(id)
        local ok, why = false, bar
        if not bar then ok, why = flow:challenge(id, { bracket = 50 }) end
        if not ok then say("no challenge yet: " .. tostring(why)) end
      end
    end
  elseif is == "asked" and waited > 5000 and not duel.accepted then flow:accept(duel.id)
  elseif is == "draft" then
    if duel.draft.seq ~= seq then seq, since = duel.draft.seq, now return end
    if waited > 3500 and flow.ORDER[seq + 1] == duel.mine and duel.picked ~= seq then
      local pool = fight:party().pool
      for _, chr in ipairs(duel.mine == "a" and { 0, 3, 4, 1, 2, 5, 6 } or { 1, 2, 5, 0, 3, 4, 6 }) do
        if pool[chr] and not duel.draft.taken[chr] then flow:pick(chr) say("picks " .. chr) break end
      end
    end
  elseif is == "preview" and waited > 9000 and not duel.said_ready then
    own = holdings(fight)
    flow:ready(duel.id)
  elseif is == "fighting" and FIRST and home == 1 and not gave and b.turn >= 4 and waited > 20000 then
    gave = fight:give_up() == true
    say("gives up on turn " .. b.turn)
  end
end)
end
LUA
}

bot_refused() { # the relay's refusal of the bot, from a run folder
    local line
    line=$(grep -hs -m 1 '^{"type":"Error"' "$1/bot.jsonl") || return 1
    echo "the relay refused the bot: $(sed 's/.*"message":"\([^"]*\)".*/\1/' <<< "$line")"
}

# Did a mod stop on an error (`frame: multiplayer/lib/x.lua:(1,2-3): ...`) or for its time? Says so, from a run folder's logs.
mod_stopped() {
    local line
    line=$(grep -hsE -m 1 '^\[mod multiplayer\] ([a-z_]+: )?(multiplayer/[^ ]*[.]lua:\(|.*took too long and was stopped)' "$1"/*.mod.log | head -n 1) || true
    [[ -n $line ]] || return 1
    echo "the mod stopped: ${line#\[mod multiplayer\] }"
}

draws_figures() { grep -rqE 'field[.]figure' --include='*.lua' "$1"; } # does this mod show others at all?

# What the logs of a run folder show: MODE bot|bot-coop|bot-fiends|two|coop|fiends, DIR, yes|no (does the mod draw figures), yes|no (are
# there duels). Prints a line per step that is met, then PASS or FAIL and the first step that is not; exits 0 or 1.
verdict() {
    python3 -I - "$@" <<'PY'
import json, os, re, struct, sys
mode, folder, figures = sys.argv[1:4]
duels = sys.argv[4:5] == ["yes"]
A, B, BOT = "PairA", "PairB", "PairBot"
shared = mode.removeprefix("bot-") in ("coop", "fiends")
# What a Pose claims, in every room: caps duels and the two parity rules; caps2 the hash without cues, fiend seats in a room of shared
# battles, and visible fiends where they can walk. Never blitzball duels: no FFXU can play those.
CAPS, CAPS2, FIENDS = 0x40 | 0x02 | 0x04, 0x50 if shared else 0x40, 0x20
KIND, ROOM = {"coop": ("1", "Co-op"), "fiends": ("2", "Fiend Master")}.get(mode.removeprefix("bot-"), ("4", "Wander"))

def text(name):
    try:
        with open(os.path.join(folder, name), encoding="utf-8", errors="replace") as f:
            return f.read()
    except OSError:
        return ""

def said(log, pattern):
    return re.search(r"\[mod multiplayer\] PAIR " + pattern, log, re.M)

# How FFXU words the end of a mod (ModHost.Fail): a script error, a time or UI budget, an exception of its own.
STOPPED = re.compile(r".*\.lua:\(|took too long and was stopped|[^:]*: more than \d+ UI calls this frame|[^:]*: \w+Exception: ")

def aside(log, who):
    """The bundled auto-battle mod is on: it has to load, to step aside and to run on. Only a stop for its load budget (a busy box) is
    excused: that shows nothing."""
    said = re.findall(r"^\[mod smart-autobattle\] (.*)", log, re.M)
    its = who + "'s Smarter Autobattle "
    if not any(line.startswith("loaded ") for line in said):
        if any(re.search(r"was stopped.*\(loading: ", line) for line in said):
            untried.append(who)
            return []
        return [(its + "loaded", False, said[-1] if said else "no line of it in the log")]
    end = next((line for line in said if STOPPED.match(line)), "")
    paused = any(line.startswith("paused: ") for line in said)
    return [(its + "stepped aside", paused, "" if paused else end), (its + "ran on after it stepped aside", not end, end)]

untried = []

def finish(steps):
    for name, ok, detail in steps:
        if not ok:
            print("FAIL: first missing step: " + name + (" (" + detail + ")" if detail else ""))
            return 1
        print("ok: " + name + (" (" + detail + ")" if detail else ""))
    if figures != "yes":
        print("PASS (without figures: this mod does not draw the others yet)")
    elif untried:
        print("PASS (Smarter Autobattle did not run for " + " and ".join(untried) + ": whether it steps aside was not tried)")
    else:
        print("PASS")
    return 0

def entered(log, who):
    at, code = said(log, r"at room=(\d+)"), said(log, r"in code=([A-Z]{4}) mode=(\d+)")
    return [
        (who + " is in the field", bool(at), "room " + at.group(1) if at else ""),
        (who + " is connected to the relay", bool(said(log, "connected")), ""),
        (who + " is in a " + ROOM + " room", bool(code) and code.group(2) == KIND,
         "code %s, mode %s" % code.groups() if code else ""),
    ]

def fought(log, who):
    """The shared battle in a player's log: its number, and the steps it met."""
    over = re.search(r"\[mod multiplayer\] battle ([0-9a-f]{8}): over \((\d+)\) after (\d+) turns, (\d+) hashes compared, (\d+) equal", log)
    apart = re.search(r"\[mod multiplayer\] (battle [0-9a-f]{8}: DESYNC.*)", log)
    turns, compared, equal = map(int, over.groups()[2:]) if over else (0, 0, 0)
    return over and over.group(1), [
        (who + " played the shared battle to its end", bool(over) and over.group(2) != "4",
         "result %s after %d turns" % (over.group(2), turns) if over else ""),
        (who + "'s game was the other's at every turn", turns > 0 and compared >= turns - 1 and compared > 0 and equal == compared and not apart,
         apart.group(1) if apart else "%d hashes compared, %d equal" % (compared, equal)),
    ]

def duelled(log, who):
    """The two duels in a player's log: of each its numbers and how it ended, and the steps it met. hashes: does the other play too?"""
    steps, ends = [], []
    fights = re.findall(r"\[mod multiplayer\] duel ([0-9a-f]{8}): we fight (\S+) for duel ([0-9a-f]{8}), rules (0x[0-9a-f]+), bracket (\d+)", log)
    for n in (0, 1):
        name = "%s's %s duel " % (who, ("first", "second")[n])
        if n >= len(fights):
            return steps + [(name + "has its battle", False, "")], ends
        battle, _, duel, rules, bracket = fights[n]
        line = r"\[mod multiplayer\] duel " + battle + ": "
        go, end = re.search(line + "Go$", log, re.M), re.search(line + r"decided on turn (\d+): (\w+)", log)
        over = re.search(line + r"over \((\w+)\) after (\d+) turns, (\d+) hashes compared, (\d+) equal", log)
        apart = re.search(line + "(DESYNC.*)", log)
        save = said(log, r"duel home %d save (\w+)" % (n + 1))
        turns, compared, equal = map(int, over.groups()[1:]) if over else (0, 0, 0)
        steps += [
            (name + "has its battle", True, "battle %s, rules %s, S.Lv %s" % (battle, rules, bracket)),
            (name + "began with one Go", bool(go), ""),
            (name + "is decided", bool(end), "%s on turn %s" % (end.group(2), end.group(1)) if end else ""),
            (name + "was played to its end", bool(over), "%s after %d turns" % (over.group(1), turns) if over else ""),
        ]
        if mode == "two":
            steps.append((name + "was the other's at every turn", compared > 0 and compared >= turns - 1 and equal == compared and not apart,
                          apart.group(1) if apart else "%d hashes compared, %d equal" % (compared, equal)))
        steps.append((name + "left the own save as it was", bool(save) and save.group(1) == "intact", save.group(0).split("PAIR ")[1] if save else ""))
        ends.append((battle, duel, end and end.group(2)))
    return steps, ends

def shows(log, who, other):
    shown = said(log, "figure shown name=" + other + r" (.*)")
    refused = said(log, "(figure refused: .*)")
    return (who + " shows " + other + "'s figure", bool(shown), (shown or refused).group(1) if shown or refused else "")

def sees(log, who, other):
    """The mod has the other where the player is, and reads its Poses. A figure is asked for only if they name a model: ffxmp-bot's
    name none, and who names none is rightly drawn as nobody. The web client's bot (mp_cross_smoke.sh --with-ffxu) names one."""
    seen = said(log, "seen name=" + other + r" (model=(\d+) .*)")
    steps = [(who + " sees " + other + " and reads its Poses", bool(seen), seen.group(1) if seen else "")]
    return steps + [shows(log, who, other)] if seen and seen.group(2) != "0" else steps

a = text("A.mod.log")
steps = entered(a, A)
if not mode.startswith("bot"):
    b = text("B.mod.log")
    steps += entered(b, B)
    mine, theirs = (said(log, "in code=([A-Z]{4})") for log in (a, b))
    steps.append(("both are in one room", bool(mine and theirs) and mine.group(1) == theirs.group(1), ""))
    for log, who, other in ((a, A, B), (b, B, A)):
        steps.append((who + " has " + other + " in its room", bool(said(log, "with .*" + other + r"\b")), ""))
    if figures == "yes":
        steps += [shows(a, A, B), shows(b, B, A)]
    if mode != "two":
        steps += [(who + " may share battles", bool(said(log, "armed " + role)), "") for log, who, role in ((a, A, "host"), (b, B, "guest"))]
        steps += aside(a, A) + aside(b, B)
        began = said(a, "begins ([0-9a-f]{8})")
        wait = said(a, "no battle yet: (.*)")
        steps.append((A + " began a battle", bool(began), (began or wait).group(1) if began or wait else ""))
        (one, met), (other, theirs) = fought(a, A), fought(b, B)
        steps += met + theirs
        steps.append(("both played the same battle", bool(one) and one == other, one or ""))
    if duels:
        (met, one), (theirs, other) = duelled(a, A), duelled(b, B)
        steps += met + theirs
        steps.append(("both say the same of both duels", len(one) == 2 and one == other, ", ".join(str(end) for _, _, end in one)))
        steps.append((A + " gave the second one up", len(one) == 2 and one[1][2] == "b_forfeits", ""))
    sys.exit(finish(steps))

joined, ids, poses, short, capped, judged, clock, events, gone = None, set(), [], 0, [], [], [], {}, []
for line in text("bot.jsonl").splitlines():
    try:
        m = json.loads(line)
    except ValueError:
        continue # the line being written
    if not isinstance(m, dict):
        continue
    kind = m.get("type")
    if m.get("event") == "start":
        judged.append(m) # (with duels: each Start, and what the web client says of it)
    if m.get("event"):
        events.setdefault(m["event"], m) # (the bot's own words on the battle: the first of each)
    if kind == "RoomLeft" or kind == "MemberLeft" and m.get("id") in ids:
        gone.append(kind)
    if kind == "Relayed" and m.get("from") in ids and m.get("server_ms"):
        clock.append(int(m["server_ms"]))
    if kind == "RoomJoined":
        joined = m.get("code")
        ids |= {p.get("id") for p in m.get("members", []) if p.get("name") == A}
    elif kind == "MemberJoined" and m.get("name") == A:
        ids.add(m.get("id"))
    elif kind == "Relayed" and m.get("channel") == 1 and m.get("from") in ids:
        p = bytes.fromhex(m.get("payload_hex", ""))
        if len(p) < 40 or p[0] != 1:
            short += 1
            continue
        poses.append(struct.unpack_from("<H5f", p, 5))
        if (p[35], p[39] & ~FIENDS) != (CAPS, CAPS2):
            capped.append((p[35], p[39]))
room = said(a, r"at room=(\d+)")
right = [p for p in poses if room and p[0] == int(room.group(1))]
steps += [
    (BOT + " joined the room", bool(joined), "code %s" % joined if joined else ""),
    (A + "'s Poses reach " + BOT, len(poses) >= 3, "%d whole, %d not" % (len(poses), short)),
    ("every Pose is whole", not short, "%d not" % short if short else ""),
    ("the Poses claim what this FFXU can do", not capped, "caps 0x%02x, caps2 0x%02x" % (capped[0] if capped else (CAPS, CAPS2))),
    ("the Poses name the room " + A + " is in", len(right) >= 3, "%d of %d" % (len(right), len(poses))),
    (A + " has " + BOT + " in its room", bool(said(a, "with .*" + BOT + r"\b")), ""),
]
if figures == "yes":
    steps += sees(a, A, BOT)
if duels:
    met, ends = duelled(a, A)
    steps += met
    for n, whose in enumerate((A, BOT)):
        m = judged[n] if n < len(judged) else {}
        steps.append(("the web client agrees with the %s duel's Start, %s's" % (("first", "second")[n], whose), bool(m) and not m.get("problem"),
                      str(m.get("problem")) if m.get("problem") else "%s bytes, rules 0x%x, battle %08x" % (m["bytes"], m["rules"], m["battle"]) if m else ""))
    steps.append(("both ended as the players left them", [end for _, _, end in ends] == ["b_forfeits", "b_forfeits"], ", ".join(str(end) for _, _, end in ends)))
if shared:
    # One game only is here: the bot has the other client's messages and rules, and no battle of its own to compare
    rules = re.search(r"battles are shared by rules (0x[0-9a-f]{2})", a)
    # (one at a fiend that has fallen is unfit: then the game chose by itself)
    took, unfit = (len(re.findall(what, a)) for what in ("PAIR played " + BOT + "'s command", r"the command for turn \d+ could not be played"))
    start, began, end = events.get("start"), said(a, "begins ([0-9a-f]{8})"), events.get("end")
    wait = said(a, "no battle yet: (.*)")
    over, (played, _) = fought(a, A)
    last = re.search(r"over \(\d+\) after (\d+) turns, .* save ([0-9a-f]{8})", a)
    seconds = (clock[-1] - clock[0]) / 1000 if clock else 0
    steps += [
        (A + " may share battles", bool(said(a, "armed host")), ""),
        ("by the rules that both know", bool(rules) and rules.group(1) == "0x83", rules.group(1) if rules else ""),
        *aside(a, A),
        (A + " began a battle", bool(began), (began or wait).group(1) if began or wait else ""),
        (BOT + " read its Start", bool(start) and start.get("rules") == 0x83 and bool(start.get("mine")),
         "rules 0x%02x, slots %s" % (start.get("rules", 0), start.get("mine")) if start else (events.get("refused") or {}).get("why", "")),
        (BOT + " was ready and heard Go", "go" in events, ""),
        played,
        (A + "'s game played " + BOT + "'s commands", took > unfit, "%d turns, %d of them not fit any more" % (took, unfit)),
        (BOT + " heard every turn's hash and the End", bool(end and last) and end.get("hashes") == int(last.group(1)) and "%08x" % end.get("hash", 0) == last.group(2),
         "%s hashes, save %08x" % (end.get("hashes"), end.get("hash", 0)) if end else ""),
        ("nobody was played for or dropped out", bool(end) and not end.get("seats") and not end.get("dropped"), "%s, %s" % (end.get("seats"), end.get("dropped")) if end else ""),
        (BOT + "'s own rules took every command of " + A + "'s", bool(end) and end.get("commands", 0) > 0 and not end.get("untaken"),
         "%s of %s not" % (end.get("untaken"), end.get("commands")) if end else ""),
        ("both were in the room for over 10 s and are there still", seconds > 10 and not gone, "%.0f s%s" % (seconds, ", " + gone[0] if gone else "")),
    ]
sys.exit(finish(steps))
PY
}

# ---- the boxes -------------------------------------------------------------------------------------------------------

on() { ssh -o BatchMode=yes -o ConnectTimeout=10 "$1" "bash -c $(printf '%q' "$2")"; } # HOST COMMAND: in bash, whatever the login shell there is

free_slots() { # HOST: its hidden slots that nobody holds (read from /proc/locks, so no lock is taken)
    local slots=3; [[ $1 == x-boss ]] && slots=2
    on "$1" "n=0; for i in \$(seq $slots); do f=\$HOME/.ffxu-headless-\$i.lock; [ -e \"\$f\" ] || { n=\$((n+1)); continue; }
        i=\$(stat -L -c %i \"\$f\"); grep -q \":\$i \" /proc/locks || n=\$((n+1)); done; echo \$n" 2>/dev/null || echo 0
}

pick_host() { # how many players it must have room for, those of this run that hold a slot already left out
    if [[ $host != auto ]]; then echo "$host"
    elif (( $(free_slots x-left) >= $1 )); then echo x-left
    else echo x-boss; fi
}

declare -A tunnel=() port_on=() remote_of=() synced=() launcher=() host_of=() run_of=() from=() waited=()
leaked='' presses=0 relay='' bot='' port='' path=/ffxmp scheme=ws

# Makes the relay reachable at 127.0.0.1 on HOST; port_on[HOST] is its port there.
reach() {
    local h=$1 try p
    [[ -z ${port_on[$h]:-} ]] || return 0
    if [[ $h == "$(hostname -s)" ]]; then port_on[$h]=$port; return 0; fi
    for try in 1 2 3; do
        p=$(on "$h" "python3 -I -c 'import socket; s = socket.socket(); s.bind((\"127.0.0.1\", 0)); print(s.getsockname()[1])'") || continue
        ssh -o BatchMode=yes -o ControlMaster=no -o ControlPath=none -o ExitOnForwardFailure=yes -o ServerAliveInterval=15 \
            -N -R "127.0.0.1:$p:127.0.0.1:$port" "$h" < /dev/null > "$dir/tunnel-$h.log" 2>&1 3>&- &
        tunnel[$h]=$!
        echo "tunnel-$h $!" >> "$dir/pids"
        for _ in $(seq 50); do
            alive "${tunnel[$h]}" || break
            if on "$h" "python3 -I -c 'import socket; socket.create_connection((\"127.0.0.1\", $p), 1).close()'" 2>/dev/null; then
                port_on[$h]=$p
                note "tunnel: $h 127.0.0.1:$p leads to the relay here (pid ${tunnel[$h]})"
                return 0
            fi
            sleep 0.2
        done
        end_pid "${tunnel[$h]}"; unset "tunnel[$h]"
    done
    return 1
}

start_player() { # A|B HOST create|join CODE
    local who=$1 h=$2 role=$3 code=$4 mods
    host_of[$who]=$h
    if [[ -z ${remote_of[$h]:-} ]]; then remote_of[$h]=$("$xleft" --host "$h" dir); remote_of[$h]=${remote_of[$h]#*:}; fi
    if (( sync )) && [[ -z ${synced[$h]:-} ]]; then
        "$xleft" --host "$h" sync "$player" > "$dir/sync-$h.log" 2>&1 || { why="the player did not sync to $h ($dir/sync-$h.log)"; return 1; }
        synced[$h]=1
        note "player synced to $h"
    fi
    reach "$h" || { why="no tunnel to $h ($dir/tunnel-$h.log)"; return 1; }
    prepare_mod "$mod" "$dir/$who.mods/multiplayer" "Pair$who" "$role" "$code" "$(kind_of "$([[ $mode == bot ]] && echo "$room" || echo "$mode")")" "$duel" \
        || { why="the mod did not copy"; return 1; }
    mods=${remote_of[$h]}/.scratch/pair-$(basename -- "$dir")/$who
    on "$h" "mkdir -p '$mods'"
    rsync -a "$dir/$who.mods/" "$h:$mods/" || { why="the mod did not reach $h"; return 1; }
    from[$who]=$(date +%Y%m%d-%H%M%S)
    # --lua-eval: only for its quit request and the player's own PID; its idle limit ends a player nobody stops
    "$xleft" --host "$h" run --headless --timeout "$timeout" -- "--devsave=$devsave" --language=en --assume-focus \
        --mods "--mods-dir=$mods" --allow-network-mods "--net-relay=$scheme://127.0.0.1:${port_on[$h]}$path" \
        --lua-eval "--lua-eval-idle=$timeout" < /dev/null > "$dir/$who.run.log" 2>&1 3>&- &
    launcher[$who]=$!
    echo "player-$who $!" >> "$dir/pids"
    note "Pair$who starts on $h (launcher pid $!)"
}

# The run folder of a player on its box: tools/xleft.sh ends its stamp with its own PID.
find_run() {
    local who=$1 found
    [[ -z ${run_of[$who]:-} ]] || return 0
    found=$(on "${host_of[$who]}" "ls -1d '${remote_of[${host_of[$who]}]}'/.scratch/*-${launcher[$who]} 2>/dev/null | sort | tail -n 1") || true
    [[ -n $found && ! $(basename -- "$found") < ${from[$who]} ]] || return 1
    run_of[$who]=$found
    note "Pair$who's run on ${host_of[$who]}: $found"
}

pull_log() { # the mod's lines of a player's log, and the auto-battle mod's, whole at every look
    find_run "$1" || return 0
    if on "${host_of[$1]}" "grep -aF -e '[mod multiplayer]' -e '[mod smart-autobattle]' '${run_of[$1]}/player.log'" > "$dir/$1.new" 2>/dev/null; then
        mv -f "$dir/$1.new" "$dir/$1.mod.log"
    fi
}

ask_quit() { # the lua-eval channel's quit request (docs/dev-tools.md, "Lua eval"), once its folder is there
    on "$1" "cd '$2/data/lua-eval' 2>/dev/null && [ ! -e req.json ] && umask 077 &&
        printf '%s' '{\"id\":\"quit-pair\",\"cmd\":\"quit\",\"code\":\"\",\"session\":\"\",\"budget\":0,\"timeout\":0}' > req.json.pair &&
        mv -f req.json.pair req.json" 2>/dev/null || true
}

# Presses Confirm in a player's game, over the same channel: a menu's first choice in a battle, and the screens after one, which
# only the player ends (a Game Over's too: the battle is over for the game once it is gone).
confirm() { # A|B
    find_run "$1" || return 0
    presses=$((presses + 1))
    on "${host_of[$1]}" "cd '${run_of[$1]}/data/lua-eval' 2>/dev/null && [ ! -e req.json ] && umask 077 && rm -f resp-pair-*.json &&
        printf '%s' '{\"id\":\"pair-$presses\",\"cmd\":\"\",\"code\":\"ffxu.dev.tap(\\\"enter\\\")\",\"session\":\"\",\"budget\":0,\"timeout\":0}' > req.json.pair &&
        mv -f req.json.pair req.json" 2>/dev/null || true
}

# The processes of a player's run on its box: those with the run's own data folder, or its stamp, as a whole argument. The
# stamp is known by its end, the launcher's PID, so a run is found before it has made its folder. Sends them SIGNAL (the
# game before its launchers; CHECK sends nothing), then prints `left PID...` or `none`; nothing when the box did not answer.
signal_run() { # A|B SIGNAL
    local h=${host_of[$1]}
    on "$h" "python3 -I - '${remote_of[$h]}' '${launcher[$1]}' '${from[$1]}' '$2'" 2>/dev/null <<'PY' || true
import os, re, signal, sys
remote, launcher, since, sig = sys.argv[1:]
stamp = r"(\d{8}-\d{6}-" + launcher + ")"
whole = re.compile("(?:(?:--exe-arg=)?--data-dir=" + re.escape(remote) + r"/\.scratch/" + stamp + "/data|" + stamp + ")")
game, rest = [], []
for pid in filter(str.isdigit, os.listdir("/proc")):
    try:
        if os.stat("/proc/" + pid).st_uid != os.getuid() or int(pid) == os.getpid(): continue
        with open("/proc/" + pid + "/cmdline", "rb") as f: argv = f.read().decode("utf-8", "replace").split("\0")
    except OSError: continue
    found = [m for m in map(whole.fullmatch, argv) if m and (m[1] or m[2]) >= since]
    if found: (game if argv[0].endswith("FFXUnity.x86_64") else rest).append(int(pid))
if sig != "CHECK":
    for pid in game or rest:
        try: os.kill(pid, getattr(signal, "SIG" + sig))
        except OSError: pass
print("left " + " ".join(map(str, game + rest)) if game or rest else "none")
PY
}

# What a player still waits for on its box (a slot, memory, the x-boss hold), from the last line of its launcher.
waits_for() {
    tail -n 1 "$dir/$1.run.log" 2>/dev/null | grep -E '^(Waiting|\[tmc\] waiting|ffx-multiplayer holds)|; retry [0-9]+/' \
        | sed -E 's/; retry [0-9]+\/[0-9]+/; retry/'
}

note_waits() { # said when it changes
    local now; now=$(waits_for "$1") || true
    [[ $now != "${waited[$1]:-}" ]] || return 0
    waited[$1]=$now
    [[ -z $now ]] || note "Pair$1 waits on ${host_of[$1]}: $now"
}

# Ends a player here and on its box: asks it to quit, then TERM, then KILL. Its launcher going is not enough: the box's side
# outlives it. The run may only start on the box meanwhile, so it is looked for at every turn.
stop_player() {
    local who=$1 pid=${launcher[$1]} h=${host_of[$1]} left='' until sig kid kids i
    until=$((SECONDS + quit_wait))
    while (( SECONDS < until )); do
        if ! alive "$pid"; then
            left=$(signal_run "$who" CHECK)
            [[ $left == left* ]] || break
        elif [[ -n $(waits_for "$who") ]]; then break # no player yet that could be asked
        fi
        if find_run "$who"; then ask_quit "$h" "${run_of[$who]}"; fi
        sleep 1
    done
    for sig in TERM KILL; do
        ! alive "$pid" && [[ $left != left* ]] && break
        if [[ -n $(waits_for "$who") ]]; then note "Pair$who had not started: $sig"
        else note "Pair$who did not quit when asked: $sig"; fi
        until=$((SECONDS + term_wait)) i=0
        while (( SECONDS < until )); do
            # again every 5 s: a launcher may have started the game since; between, they get time to clean up
            left=$(signal_run "$who" "$( (( i++ % 5 )) && echo CHECK || echo "$sig")")
            [[ -n $left ]] || break
            [[ $left == none ]] && ! alive "$pid" && break
            sleep 1
        done
    done
    kids=$(ps -o pid= --ppid "$pid" 2>/dev/null) || true # its ssh client, which it does not take with it
    alive "$pid" || kids=''
    end_pid "$pid"
    for kid in $kids; do end_pid "$kid"; done
    for i in 1 2 3 4 5; do
        left=$(signal_run "$who" CHECK)
        [[ $left != none ]] || break
        sleep 1
    done
    case $left in
        none) ;;
        left*) leaked=1; note "STILL RUNNING on $h: Pair$who, pids ${left#left }" ;;
        *) leaked=1; note "NOT CHECKED on $h: Pair$who (the box did not answer); its stamp ends in -$pid" ;;
    esac
    # tools/xleft.sh brings the whole log home; after a KILL it may not have
    find_run "$who" || return 0
    rsync -a "$h:${run_of[$who]}/player.log" "$dir/$who.player.log" 2>/dev/null || true
}

stopping=0
stop_all() {
    local who h
    (( ! stopping )) || return 0
    stopping=1
    trap '' INT TERM HUP
    set +e
    for who in "${!launcher[@]}"; do stop_player "$who"; done
    [[ -z $bot ]] || end_pid "$bot"
    for h in "${!tunnel[@]}"; do end_pid "${tunnel[$h]}"; done
    [[ -z $relay ]] || end_pid "$relay"
    # the copies of the mod are switched on and carry the driver: none stays
    for h in "${!remote_of[@]}"; do
        [[ -z ${remote_of[$h]} ]] || on "$h" "rm -rf -- '${remote_of[$h]}/.scratch/pair-$(basename -- "$dir")'" \
            || note "the mod's copy may still be on $h: ${remote_of[$h]}/.scratch/pair-$(basename -- "$dir")"
    done
    rm -rf -- "$dir/A.mods" "$dir/B.mods"
    note "stopped$([[ -z $leaked ]] || echo ', but not all (see above)'): players ${launcher[*]:-none}, bot ${bot:-none}, tunnels ${tunnel[*]:-none}, relay ${relay:-none}"
}

gone() { # what of ours has ended although the run goes on
    local who h
    [[ -z $relay ]] || alive "$relay" || { echo "the relay ended"; return 0; }
    for h in "${!tunnel[@]}"; do alive "${tunnel[$h]}" || { echo "the tunnel to $h ended"; return 0; }; done
    for who in "${!launcher[@]}"; do alive "${launcher[$who]}" || { echo "Pair$who's player ended ($dir/$who.run.log)"; return 0; }; done
    [[ -z $bot ]] || alive "$bot" || { echo "the bot ended ($dir/bot.log)"; return 0; }
    bot_refused "$dir" || mod_stopped "$dir"
}

start_bot() { # beside PairA, round the place it stands. A room FFXU makes lets in only who asks for handover.
    local at code more=()
    [[ $duel != yes ]] || more=(--duel both)
    at=$(sed -n 's/.*PAIR at room=\([0-9]*\) x=\(\S*\) y=\(\S*\) z=\(\S*\).*/\1 \2,\3,\4/p' "$dir/A.mod.log" | head -n 1)
    code=$1
    printf '{"op":"join","code":"%s"}\n' "$code" > "$dir/bot.in"
    "$bin/ffxmp-bot" --server "127.0.0.1:$port" --name PairBot --color 0xffb74dff --presence-sim --room "${at%% *}" --features handover \
        --handover-answer decline $([[ $room == wander ]] || echo "--battle=$room") \
        "${more[@]}" "--center=${at#* }" --radius 25 --lap 10 --linger never --hide Pong,PingTable,LinkTable,Ack \
        < "$dir/bot.in" > "$dir/bot.jsonl" 2> "$dir/bot.log" 3>&- &
    bot=$!
    echo "bot $!" >> "$dir/pids"
    note "PairBot joins $code and walks round ${at#* } in room ${at%% *} (pid $bot)"
}

# The part of a duel a player is in, as its driver says it: free, draft, fighting...
part_of() { # nothing while there is no log yet
    [[ ! -f $dir/$1.mod.log ]] || sed -n 's/.*PAIR duel is //p' "$dir/$1.mod.log" | tail -n 1
}

declare -A pictured=() pictures=() pictured_at=()
picture() { # A|B NAME: of its window, into the run folder
    [[ -n ${run_of[$1]:-} ]] || return 0
    "$xleft" --host "${host_of[$1]}" shot "$(basename -- "${run_of[$1]}")" "$dir/$2.png" > "$dir/$2.shot.log" 2>&1 \
        || note "no picture of Pair$1 ($dir/$2.shot.log)"
}
# One in every part of a duel, and while it is fought another each 15 s.
picture_duel() {
    local now; now=$(part_of "$1")
    [[ -n $now ]] || return 0
    if [[ $now == "${pictured[$1]:-}" ]]; then
        [[ $now == fighting && ${pictures[$1]:-0} -lt 60 ]] && (( SECONDS - ${pictured_at[$1]} >= 15 )) || return 0
    fi
    pictured[$1]=$now pictured_at[$1]=$SECONDS pictures[$1]=$(( ${pictures[$1]:-0} + 1 ))
    picture "$1" "$(printf '%s-%02d-%s' "$1" "${pictures[$1]}" "$now")"
}

main() {
    exec 3>&1 # (note's; what runs in the background does not get it, or it would keep a reader of ours waiting)
    # not local: the EXIT trap (stop_all) reads them once main is gone
    duel=no mode='' room=wander host=auto player=$root/.build/player/linux64 sync=1 mod='' devsave=7 url='' timeout='' shot=0 bin=''
    dir='' why='' figures=no second=0 code='' lines=0 met=0 status=1
    local first who
    mod=$root/unity/FFXUnity/Assets/StreamingAssets/mods/multiplayer
    while (( $# )); do
        case $1 in
            --bot|--two|--coop|--fiends) [[ -z $mode ]] || die "one of --bot, --two, --coop and --fiends"; mode=${1#--}; shift; continue ;;
            --no-sync) sync=0; shift; continue ;;
            --duel) duel=yes; shift; continue ;;
            --shot) shot=1; shift; continue ;;
            --room|--host|--player|--mod|--devsave|--relay|--timeout) (( $# > 1 )) || die "$1 needs a value" ;;
            *) usage ;;
        esac
        case $1 in
            --room) room=$2 ;; --host) host=$2 ;; --player) player=$2 ;; --mod) mod=$2 ;; --devsave) devsave=$2 ;;
            --relay) url=$2 ;; --timeout) timeout=$2 ;;
        esac
        shift 2
    done
    [[ -n $mode ]] || usage
    [[ $room =~ ^(wander|coop|fiends)$ ]] || die "--room is wander, coop or fiends"
    [[ $mode == bot || $room == wander ]] || die "--room goes with --bot: --coop and --fiends are two players"
    [[ $duel == no || $mode == bot || $mode == two ]] || die "--duel goes with --two, and with --bot for the web client"
    [[ $duel == no || $room == wander ]] || die "--duel and --room $room are two runs: the duels are fought in a Wander room"
    [[ -n $timeout ]] || { timeout=900; [[ $duel == no ]] || timeout=2400; }
    [[ $host =~ ^(auto|x-left|x-boss)$ ]] || die "--host is auto, x-left or x-boss"
    [[ $devsave =~ ^[1-9][0-9]*$ ]] || die "--devsave is a developer save's number, 1 or more"
    [[ $timeout =~ ^[1-9][0-9]*$ ]] || die "--timeout is in seconds"
    if [[ -n $url ]]; then
        port=$(relay_port "$url") || die "--relay takes a relay on this machine only (ws://127.0.0.1:PORT/ffxmp or tcp://127.0.0.1:PORT), not $url"
        scheme=${url%%:*} path=${url#*://127.0.0.1:"$port"}
    fi
    bin=${FFXU_MP_BIN:-}
    [[ -n $bin || -z ${FFXU_TEST_RELAY_BIN:-} ]] || bin=$(dirname -- "$FFXU_TEST_RELAY_BIN")
    [[ -n $bin ]] || die "set FFXU_MP_BIN to the folder with ffx-multiplayer-server and ffxmp-bot"
    [[ -n $url || -x $bin/ffx-multiplayer-server ]] || die "no relay at $bin/ffx-multiplayer-server"
    [[ $mode != bot || -x $bin/ffxmp-bot ]] || die "no bot at $bin/ffxmp-bot"
    (( ! sync )) || [[ -x $player/FFXUnity.x86_64 ]] || die "no player at $player: tools/unity.sh build linux64, or --no-sync"
    [[ -f $mod/mod.toml ]] || die "no mod at $mod"

    dir=$root/.scratch/mp-pair/runs/$(date +%Y%m%d-%H%M%S)-$$
    mkdir -p "$dir"
    : > "$dir/pids"
    draws_figures "$mod" && figures=yes
    trap stop_all EXIT
    trap 'exit 130' INT; trap 'exit 143' TERM; trap 'exit 129' HUP
    SECONDS=0
    note "mp-pair --$mode$([[ $room == wander ]] || echo " --room $room"), logs in $dir"
    if [[ -z $url ]]; then
        port=$(free_port)
        "$bin/ffx-multiplayer-server" --bind "127.0.0.1:$port" --handover > "$dir/relay.log" 2>&1 3>&- &
        relay=$!
        echo "relay $relay" >> "$dir/pids"
        wait_port "$port" "$relay" || { echo "FAIL: the relay did not start ($dir/relay.log)"; exit 1; }
        note "relay on 127.0.0.1:$port (pid $relay)"
    fi
    start_player A "$(pick_host "$([[ $mode == bot ]] && echo 1 || echo 2)")" create '' || { echo "FAIL: $why"; exit 1; }

    while :; do
        for who in "${!launcher[@]}"; do pull_log "$who"; note_waits "$who"; done
        status=0
        verdict "$mode$([[ $room == wander ]] || echo "-$room")" "$dir" "$figures" "$duel" > "$dir/verdict.txt" || status=$?
        met=$(grep -c '^ok: ' "$dir/verdict.txt" || true)
        if (( met > lines )); then
            while IFS= read -r first; do note "$first"; done < <(sed -n "$((lines + 1)),${met}p" "$dir/verdict.txt")
            lines=$met
        fi
        (( status )) || break
        if (( ! second )); then
            code=$(sed -n 's/.*PAIR in code=\([A-Z]*\) .*/\1/p' "$dir/A.mod.log" 2>/dev/null | head -n 1) || true # no log yet
            if [[ -n $code ]]; then
                second=1
                if [[ $mode == bot ]]; then start_bot "$code"
                else start_player B "$(pick_host 1)" join "$code" || break; fi
            fi
        fi
        if [[ $mode == coop || $mode == fiends || $room != wander ]] && grep -qs 'PAIR begins' "$dir/A.mod.log"; then
            confirm A; [[ $mode == bot ]] || confirm B
        fi
        if [[ $duel == yes ]]; then
            for who in "${!launcher[@]}"; do
                [[ $(part_of "$who") != @(fighting|decided) ]] || confirm "$who"
                (( ! shot )) || picture_duel "$who"
            done
        fi
        why=$(gone) && break
        (( SECONDS < timeout )) || { why="$timeout s are over"
            for who in "${!waited[@]}"; do [[ -z ${waited[$who]} ]] || why+="; Pair$who still waits on ${host_of[$who]}: ${waited[$who]}"; done
            break; }
        sleep 2
    done
    if (( shot )); then
        for who in "${!launcher[@]}"; do
            picture "$who" "$who"
        done
    fi
    stop_all
    if [[ -n $leaked ]]; then
        status=1
        sed -i 's/^PASS.*/FAIL: every step was met, but a player may be left on its box/' "$dir/verdict.txt"
    fi
    [[ -z $why ]] || (( ! status )) || echo "$why" >> "$dir/verdict.txt"
    for who in "${!launcher[@]}"; do note "Pair$who ran on ${host_of[$who]}"; done
    sed '/^ok: /d' "$dir/verdict.txt" | while IFS= read -r first; do note "$first"; done
    exit "$status"
}

[[ ${BASH_SOURCE[0]} != "$0" ]] || main "$@"
