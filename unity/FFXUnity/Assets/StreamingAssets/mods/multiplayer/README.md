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
- What is shown: a member in our room, as a figure with their name and colour (a dark colour is raised until the name can be
  read, there and in the chat). One who is in a battle, loading or without a character, or in another room, is hidden, and
  so is one whose link is lost or who is away: their card says which, and not "here", until they are back. Figures move by the relay's clock and are smoothed by FFXU. While our own link is being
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

## Chat

**Off until you turn it on**: Settings › Mods › Multiplayer, "Chat". It starts with the next Connect, and needs a relay
that chats; with any other there is no chat window and nothing of chat is sent. Turning it off ends it at once: the relay
is told that you hear nothing and take no direct messages, and the window and the lines over the heads go. Turned on
again on the same connection, it goes on at once.

- **The window** stands at the bottom left and can be moved. Press **/** (or L, N or B, when another mod has it; the window
  names the key) or "Write" to write. The / you press stands in the field already, so `/block Yuna` can be typed right on: a
  line that begins with a slash is a command and is never said to anybody. To say something, take the slash out, or open the
  field with "Write". Enter sends; an empty line, or a slash alone, closes the field. Enter does not open
  it, since it is the game's own Confirm. After Esc the field stays there without the keys. Esc › Mods ›
  Multiplayer, "Show the chat window", hides it and brings it back. In battles, cutscenes and talks the window is away and
  the key does nothing; a line you had begun is there when you open the field again.
- **Where a line goes**: Party (your room), Region (everybody in the same region of Spira who listens), World (the whole
  relay), DM (one player).
- **Your region** goes by the game's own place, the one its save screens name. Another region counts once you have been in
  it for 3 seconds, which is the relay's rule for every client. Battles and loads do not count, but what came before them
  does. The same goes for a place of no
  region: after 3 seconds you hear no region, and the Region tab says so until you are in one again. A battle keeps the
  region you were in.
- A line has up to 200 characters. One that the relay refuses is explained in the window and goes back into the field.
- **Over the heads**: what a member says in Party or Region stands in place of their name for 6 seconds, in quotation marks
  and cut to 24 letters with them. Your own lines are in the window only.
- **What you hear**, in Settings › Mods: World chat, Region chat, and direct messages from nobody (as it comes), your
  room or anyone. Until you open them, somebody you write to cannot answer you with one.
- **Who** lists the players; `/who yu` those whose names start so. Pick one to write to them or to block them.
  `/dm Name text` writes to somebody at once. A DM partner is shown as online, offline or reconnecting.
- **Block** (or `/block Name` for a name you have met, `/unblock Name`) hides all that a name says, what it said before too, and tells the relay to
  drop its DMs. It goes by the whole name: "Yuna#2" is not "Yuna".
- **When more is said than can be read** (a full room that talks without a pause at 10 frames a second, or a game that stood
  still), at most 256 lines wait. Those that find no room are let go, and their scope says "Earlier messages were missed."
  once for them. The answer to your own line is never let go.
- **What is kept**: older lines come from the relay, which keeps some of World and Region; DMs have no history. FFXU keeps
  200 lines a scope while it runs and **writes no chat to disk, only the names you blocked**.

## Playing with the desktop mod's players: the rules this mod keeps

- It creates and joins **Wander** rooms only. Co-op, Fiend Master and Hunt rooms are listed in grey; a line under the list
  says that they need a later version of the mod.
- It claims no Pose capability, in the Hello or anywhere else.
- It drops channels 3, 9 and 10 (battles, duels, blitzball duels) unread and sends nothing on them.
- FFXU's own channel is 0xF0: each FFXU member sends one sticky announce there after joining ("FFXU", u8 version, u8 n and
  n feature names, u8 length and a data hash; no features and no hash yet). Other clients ignore it.
- It takes the host's role when the relay offers it in a Wander room, and declines ("unable", why 3) on its way out of a
  room. Offers and the relay's probes are answered from the game's own frames only, so a game that hangs looks like one.
- A room that is not a Wander room is left **at once**, before the announce: a code can lead into one, and a Wander room's
  host may turn it into one. (`lib/ffxu_announce.lua` also has the later rule, for a version that can share battles: leave
  after 5 seconds if a member who was there has not announced FFXU. Nothing starts that wait yet.)
- What others send is bounded a frame, so that no flood brings a frame to the 20,000 steps the mod may be stopped
  after (at most 17,980 in the tests: floods in rooms of 8 and of 16, with chat and without, a whole room walking through a door
  together, and a full room left and joined again). Of what waits to be read, only a member's newest update, link state
  and announce count, and only the room's newest settings and table of pings: a game that stood still for two minutes
  comes back to its room.
- **One** member sending all the relay allows (300 messages and 1 MiB a second) does not fill the link's inbox at 10
  frames a second or more, not even while the others walk (tested for 55 s, 8 members at 20 Poses a second each and 16
  at 15) or say all the relay lets them (15 Poses each). **Several at once can**: the link then closes with "inbox full",
  and the player is out of the room. So can one at under 10 frames a second, and one at 10 in a room of 16 while this
  player sends a long `/dm` every few seconds. This version cannot remove a member, even as the host.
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
- **Long messages**: only a Start is longer than 8 KiB. From the host's Go to its End none can count, so one that long is not
  even looked at then: a look costs by the length, and 33 KiB of them at the relay's limit took more than a slow game has.
- Where fiend seats and both parity rules are there, our Pose claims Fiend Master (bit 0x10 of its last byte), and nothing else.

## Not there yet

Watching a room as a spectator, and removing members or changing a room's settings as its host.

## Files

`main.lua` joins the parts and pumps the link; `lib/proto.lua` the messages, `lib/room.lua` the room, `lib/handover.lua`
who hosts, `lib/ffxu_announce.lua` channel 0xF0, `lib/pose.lua` where a player is, `lib/avatars.lua` the figures,
`lib/place.lua` the places' names, `lib/lobby.lua` the window; `lib/chat.lua` the chat's messages and what was said,
`lib/chat_ui.lua` its window, `lib/ink.lua` colours one can read, `lib/regions.lua` the regions of Spira. Tests: EditMode `MultiplayerModTests`,
`MultiplayerPresenceTests` and `MultiplayerChatTests` (`FFXU_TEST_CHAT_VECTORS` names the relay's `docs/chat-vectors.json`;
`tools/tests/net_relay_tests.sh MultiplayerMod` adds two players in a room of a real relay;
`FFXU_TEST_PRESENCE_VECTORS` names the relay's `docs/presence-vectors.json`).
