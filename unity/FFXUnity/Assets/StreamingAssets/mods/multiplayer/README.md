# Multiplayer

FFXU's multiplayer mod, over an ffx-multiplayer relay. It is **off by default in every build**.

## What works in this slice

- Connect to the relay with a name and a colour (both kept across restarts).
- The open rooms: code, name, mode, players, password. Create a Wander room (name, password, 2 to 8 players), or join
  one by its code or from the list, with its password.
  The rooms that can be joined come first, each kind by name, whatever order the relay lists them in.
- The room's members: the host, who plays FFXU, whose link is quiet, lost or away, pings. Leave.
- The others who are in the same room of the game walk there as figures with their names, and the window says where each
  member is.
- A short cut of the network does not lose the room: FFXU's link resumes it. When the relay itself goes, the window names
  the room that went with it.

## Turning it on

1. Settings › Mods: turn "Multiplayer" on.
2. Settings › Mods: turn "Allow network mods" on. Without it the mod runs but opens no link.
3. Give a relay address. There is none built in; `--net-relay=URL` names one for a single run
   (`tcp://host:port`, `ws://host:port/ffxmp` or `wss://host/ffxmp`), `NetworkRelay` in FFXU's settings.json one for
   every run. The Settings pages have no row for it yet.
4. Esc › Mods › Multiplayer: "Show the multiplayer window", then Connect. Nothing connects before that press.

A mod never sees or names the address, so before connecting the window only says "the relay set in FFXU". An automated run
reaches only a relay on this machine. Passwords are neither stored nor logged.

## Seeing each other (presence)

What is sent, in a Wander room only and while the link is up:

| What | Channel | How often |
|---|---|---|
| Pose: room, position, facing, speed, step rate, avatar, and state bits (in a battle, in a menu, loading, typing...) | 1, kept by the relay for who joins later | at most 15 times a second while something changes, once a second when nothing does |
| Place: the room's number and its name, cut to 96 bytes | 2, not kept | on joining and on each change of room (again if the name is put right just after) |

- **No capability is advertised**: both capability bytes of every Pose are 0. Its tail about the Possess mode claims
  nothing: slot 0xFF, key 0.
- What is shown: a member in our room, as a figure with their name and colour. One who is in a battle, loading or without
  a character, or in another room, is hidden, and so is one whose link is lost or who is away: their card says which, and
  not "here", until they are back. Figures move by the relay's clock and are smoothed by FFXU. While our own link is being
  resumed nobody is drawn.
- The members' cards show the name of each one's place, cut to 60 letters, and "here" for those in our room. Of somebody
  who was in the relay's room before us and stands elsewhere, the name is known only once they change rooms: "Elsewhere"
  until then, and "Unknown" before their first Pose. Places are for show only: nothing is decided by one.
- **Your avatar** (in the window): Auto, or one of Tidus, Yuna, Auron, Kimahri, Wakka, Lulu and Rikku; it is kept across
  restarts. Auto goes by the place among the players in join order, and so does a member whose Pose names none of the
  seven. That is the rule all clients share, so when somebody leaves, everybody after them on Auto becomes the figure
  before, once, and in every client the same. Who wants to keep theirs picks one.
- What it costs with everybody walking (EditMode on local-box, 3000 frames a run, lobby and presence together, 12 runs on a
  box that also did other work): 0.29 to 0.48 ms a frame on average with 8 members, 0.49 to 0.63 ms with 8 more who watch,
  p99 1.3 to 5.3 ms, the window open or shut. The longest single frame of every run, 34 to 69 ms, had a garbage collection
  of the whole editor in it (one to three frames a run have one). The longest without one took 5 to 13 ms in ten runs and
  31 and 34 ms in two, for which no cause is known. The mod itself makes garbage, more with more players walking. What a
  collection costs in a player was not measured.

## Playing with the desktop mod's players: the rules this mod keeps

- It creates and joins **Wander** rooms, and where FFXU can share battles **Co-op** and **Fiend Master** rooms (below). Hunt
  rooms are listed in grey; a line under the list says that they need a later version of the mod.
- It claims no Pose capability but one, Fiend Master, and that only in a room of shared battles where all play FFXU (below).
- It drops channels 9 and 10 (duels, blitzball duels) unread and sends nothing on them, nor on channel 3 (battles) out of a room
  of shared battles.
- FFXU's own channel is 0xF0: each FFXU member sends one sticky announce there after joining ("FFXU", u8 version, u8 n and
  n feature names, u8 length and a data hash: what this FFXU can share, and the digest of its battle data). Other clients
  ignore it.
- It answers every host offer "decline, unable" (why 3). It answers the relay's probes while it hosts, from the game's
  own frames only, so a game that hangs looks like one.
- A room of a mode this FFXU cannot play is left **at once**, before the announce: a code can lead into one, and a host may turn
  a room into one. A room of shared battles is left after 5 seconds when a member who was there has not announced FFXU
  (`lib/ffxu_announce.lua`).
- What others send is bounded a frame, so that no flood brings a frame to the 20,000 steps the mod may be stopped
  after (at most 17,854 in the tests: floods in rooms of 8 and of 16, a whole room walking through a door
  together, and a full room left and joined again). Of what waits to be read, only a member's newest update, link state
  and announce count, and only the room's newest settings and table of pings: a game that stood still for two minutes
  comes back to its room.
- **One** member sending all the relay allows (300 messages and 1 MiB a second) does not fill the link's inbox at 10
  frames a second or more, not even while the others walk (tested for 55 s, 8 members at 20 Poses a second each and 16
  at 15). **Several at once can**: the link then closes with "inbox full", and the player is out of the room. So can
  one at under 10 frames a second. This version cannot remove a member, even as the host.
- In a room, a message over 8 KiB is dropped unread and counted; outside one, over 128 KiB (some 900 long-named rooms).
- During a flood the window is drawn once a second instead of five times.
- The relay does not say which message it dropped for its rate ("too fast"). When it says so within 3 seconds of the
  announce, the announce goes out again a second later.

## Shared battles: Co-op and Fiend Master

They wait for FFXU: only where `ffxu.battle_sync` (mod API 61) has **both parity rules** does the lobby offer Co-op rooms, and
Fiend Master rooms only where it has **fiend seats** too. Until then all of the above holds as it stands. Everybody in such a
room plays FFXU with the same battle data, or nothing is shared and the room is told whose game it is.

- **Who plays the fiends**: whoever presses "Play the fiends" in the room (SetState's role 1). The members' cards and the row
  "Fiends" show it. Several share them, slot by slot. When everybody wants them the host plays the party; when nobody does,
  the fiends act on their own, as in Co-op. A wish that changes during a battle counts from the next one.
- **A fiend's turn**: its player gets a window with its moves (MP, reach; a grey one cannot be used now) and, for the picked
  one, its targets. While the pointer is over the window the number keys pick too, and Backspace goes back. "Act on instinct"
  leaves the choice to the fiend. So does a turn whose time is up, a fiend with nothing to choose from, and a move that the
  game does not take: a fiend never holds a battle up.
- **When its player goes** (leaves, is removed, falls silent) the fiends go to another who plays fiends, or else act on their
  own. What the player chose before that is still played, in every game.
- **Overdrives** (`lib/overdrive.lua`, mod API 64), where `ffxu.battle_sync` says `overdrives`: only who commands the character
  plays the mini-game, and every other game waits for that score. Nobody else's counts, the host's neither; taking turns it is
  the player whose command it was. All games in the room can do it or no battle is shared. FFXU has to hold the Overdrives before
  a battle begins, so a host asks for them while it waits for one; when it did not hold them the battle is the host's alone.
  However a shared battle ends, the mod lets go of them: FFXU does not do that by itself.
- **Rally** (`lib/rally.lua`, members who walk in later) is **not there**: FFXU refuses a Start with latecomers. The guest's side is
  written and tested over a made-up FFXU, behind `rally` in `supported()`, which no FFXU says. The host never plans latecomers, the
  mod claims nothing of it, and a party that falls while somebody is on the way has no answer yet.
- **Long messages**: only a Start is longer than 8 KiB. From the host's Go to its End none can count, so one that long is not
  even looked at then: a look costs by the length, and 33 KiB of them at the relay's limit took more than a slow game has.
- Where fiend seats and both parity rules are there, our Pose claims Fiend Master (bit 0x10 of its last byte), and nothing else.

## Not there yet

Chat, marks, watching a room as a spectator, and removing members or changing a room's settings as its host.

## Files

`main.lua` joins the parts and pumps the link; `lib/proto.lua` the messages, `lib/room.lua` the room, `lib/handover.lua`
who hosts, `lib/ffxu_announce.lua` channel 0xF0, `lib/pose.lua` where a player is, `lib/avatars.lua` the figures,
`lib/place.lua` the places' names, `lib/lobby.lua` the window. The shared battles: `lib/battle.lua` the rules, `lib/battle_proto.lua` their
messages, `lib/seats.lua` and `lib/turns.lua` who commands whom and when, `lib/fiend_master.lua` and `lib/fiend_ui.lua` the
fiends' players, `lib/battle_hud.lua` the battle's window, `lib/overdrive.lua` and `lib/rally.lua` as above. Tests: EditMode `MultiplayerModTests` and
`MultiplayerPresenceTests` (`tools/tests/net_relay_tests.sh MultiplayerMod` adds two players in a room of a real relay;
`FFXU_TEST_PRESENCE_VECTORS` names the relay's `docs/presence-vectors.json`).
