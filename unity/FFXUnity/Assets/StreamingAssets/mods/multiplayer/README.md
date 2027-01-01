# Multiplayer

FFXU's multiplayer mod, over an ffx-multiplayer relay. It is **off by default in every build**.

## What works

- Connect to the relay with a name and a colour (both kept across restarts).
- The open rooms: code, name, mode, players, password. Create a Wander, Co-op or Fiend Master room (name, password, 2 to 8
  players), or join one by its code or from the list, with its password.
  The rooms that can be joined come first, each kind by name, whatever order the relay lists them in.
- The room's members: the host, who plays FFXU, whose link is quiet, lost or away, pings. Leave.
- The others who are in the same room of the game walk there as figures with their names, and the window says where each
  member is. Arrows, pings and waypoints on the map; chat; a way to the host's room; visible fiends; others' scenes.
- Shared battles, for the party's players and the fiends', also with players of the desktop mod and the web version.
- Duels, three characters against three, with any of them too.
- A short cut of the network does not lose the room: FFXU's link resumes it. When the relay itself goes, the window names
  the room that went with it.

## Turning it on

1. Settings › Mods: turn "Multiplayer" on.
2. Settings › Mods: turn "Allow network mods" on. Without it the mod runs but opens no link.
3. Give a relay address. There is none built in; `--net-relay=URL` names one for a single run
   (`tcp://host:port`, `ws://host:port/ffxmp` or `wss://host/ffxmp`), `NetworkRelay` in FFXU's settings.json one for
   every run. The Settings pages have no row for it yet.
4. Esc › Mods › Multiplayer: "Show the multiplayer window", then Connect. Nothing connects before that press.

**The window's key** opens and closes it too, in the field: `.` when it is free, else `6`, else the numpad's `/`. FFXU's own
"Battle camera: next" is on `.`, so it is `6` until you give that another key in Settings › Controls. The row in
Esc › Mods names the key you have, and Settings › Controls lists it. To choose another, name it in the mod's `settings.toml`:
`lobby = "Numpad7"` under `[keys]`, with a key that nobody else has. The key does nothing while you type, nor in battles
and the game's menus, where the window is away.

A mod never sees or names the address, so before connecting the window only says "the relay set in FFXU". An automated run
reaches only a relay on this machine. Passwords are neither stored nor logged.

## Seeing each other (presence)

What is sent, in a room this version plays in and while the link is up:

| What | Channel | How often |
|---|---|---|
| Pose: room, position, facing, speed, step rate, avatar, and state bits (in a battle, in a menu, loading, typing...) | 1, kept by the relay for who joins later | at most 15 times a second while something changes, once a second when nothing does |
| Place: the room's number and its name, cut to 96 bytes | 2, not kept | on joining and on each change of room (again if the name is put right just after) |

- What a Pose **claims** (its two capability bytes; a host chooses its battles' rules and turns rules of the room on by them)
  is only what this game can do now. In the first, `caps`: both parity rules (0x02, 0x04) in every room, where FFXU can share
  battles, and duels (0x40), which are fought by both of them, while this game can fight one; 0x80 beside it says that its
  player takes none just now. In the second, `caps2`: the hash without the cues (0x40) with the parity rules, Fiend Master (0x10)
  in a room of shared battles, and visible fiends (0x20) where FFXU can begin their battles. So it is 0x46 and 0x40 as a rule,
  and 0x50 where battles are shared. Never blitzball duels (`caps2` 0x01, 0x02): no FFXU can play those yet.
- What is shown: a member in our room, as a figure with their name and colour (a dark colour is raised until the name can be
  read, there and in the chat). One who is in a battle, loading or without a character, or in another room, is hidden, and
  so is one whose link is lost or who is away: their card says which, and not "here", until they are back. Figures move by the relay's clock and are smoothed by FFXU. While our own link is being
  resumed nobody is drawn.
- The members' cards show the name of each one's place, cut to 60 letters, and "here" for those in our room. Of somebody
  who was in the relay's room before us and stands elsewhere, the name is known only once they change rooms: "Elsewhere"
  until then, and "Unknown" before their first Pose. Places are for show only: nothing is decided by one.
- **Your avatar** (in the window), kept across restarts: Auto, "Ring only", or one of the fourteen that the web version and the
  desktop mod have too. They go out in the Pose under the numbers all three use:

  | | | | |
  |---|---|---|---|
  | 1 Tidus | 2 Yuna | 3 Auron | 4 Kimahri |
  | 5 Wakka | 6 Lulu | 7 Rikku | 8 Seymour |
  | 0x20EE Jecht | 0x20FA Braska | 0x20F8 Yunalesca | 0x2101 Cid |
  | 0x211B Maester Kinoc | 0x20AF Botta | | |

  Yunalesca has no run in the game: where others run she walks, faster. So the others see her in both looks, and so you see
  yourself in Remastered. In Classic your own character moves with Tidus's motions, whoever it is, and runs with his.
- **Auto** goes by the place among the players in join order, round the first seven, and sends that number. It is the rule all
  clients share, so when somebody leaves, everybody after them on Auto becomes the figure before, once, and in every client
  the same. Who wants to keep theirs picks one.
- **Ring only** sends 0: "just my color ring" in the web version and the desktop mod, which draw a ring on the ground and no
  character. FFXU draws no rings, so here such a player is an arrow on the map and a card in the window, without a figure or a
  name in the field. A number nobody here knows is drawn as nobody too, as the others do it. An FFXU older than this draws
  the Auto figure for both, and for the last four of the fourteen.
- **In a room you are drawn as your avatar too**, on Auto as well, but not with "Ring only", which leaves your own looks
  alone: whoever the Walking model mod has you walk as, and in whatever clothes, waits meanwhile (API 71) and is back when
  you are out of the room, however that came. The game itself decides as ever where a walking model is drawn at all:
  battles and story scenes show the story's own people.
- What it costs with everybody walking (EditMode, 3000 frames a run, lobby and presence together, 12 runs on a
  box that also did other work): 0.29 to 0.48 ms a frame on average with 8 members, 0.49 to 0.63 ms with 8 more who watch,
  p99 1.3 to 5.3 ms, the window open or shut. The longest single frame of every run, 34 to 69 ms, had a garbage collection
  of the whole editor in it (one to three frames a run have one). The longest without one took 5 to 13 ms in ten runs and
  31 and 34 ms in two, for which no cause is known. The mod itself makes garbage, more with more players walking. What a
  collection costs in a player was not measured.

## Who hosts

- The relay offers the host's role to somebody else when the host leaves, is lost, or hands it over. In a room this mod can play
  it says yes, unless it is on its way out of the room ("unable", why 3). A toast tells you when you became the host.
- Offers and the relay's probes are answered from the game's own frames only, so a game that hangs looks like one.
- While it is being settled who hosts, no battle is begun and nobody is offered the way to the host.
- There is no button yet to hand the role over.

## Marks: arrows, pings and waypoints

- **Arrows**: everybody drawn as a figure in your room is an arrow on the minimap too, in their colour; "Ring only" players
  are an arrow alone.
- **Ping** (`,`): marks the spot you stand on for 8 seconds. One every 2 seconds.
- **Waypoint** (`;`): stands where you stand until you press the key within 20 units of it. Who joins later sees it too.
- When another mod has those keys, `9` and `0` are asked for; a toast names the keys in the first room you join.
- Channel 6, 23 bytes a mark. It carries no text: the label is the member's name. Of the others' pings one a member in
  1.5 seconds and four a second in all are shown.
- Marks are away in a battle and in other rooms of the game, and come back if they still stand.

## Following the host

- **Random battles.** In a Wander room everybody keeps their own. In a room of another mode a guest has none, unless the
  room's settings say otherwise (`guest_encounters_off`): the host's are the ones all play. Where the room's fiends walk about
  to be seen, nobody has random battles. They come back when you become the host, are alone, leave, disconnect or turn the
  mod off, and while the room has no host. Story battles are never touched.
  `lib/quiet.lua` is the only file that asks the game for this: what follows the host and the visible fiends each say what
  they want, and random battles return only when neither wants them off.
- When the host is in another room of the game, a small window offers **Go there** (or F10; 8, 7 or 6 when FFXU or another mod
  has that key) and **Not now**. You are never moved without pressing it. The game may refuse (a menu, a talk, a cutscene, a
  battle): the toast says why.

## Chat

**Off until you turn it on**: Settings › Mods › Multiplayer, "Chat". It starts with the next Connect, and needs a relay
that chats; with any other nothing of chat is sent. Turning it off ends it at once: the relay is told that you hear
nothing and take no direct messages, and the window and the lines over the heads go. Turned on again on the same
connection, it goes on at once.

**Without chat the window says what is missing**, and only when you ask for it: with "Show the chat window", or by turning
Chat on. It names the one thing that is in the way (Chat is off, no connection, a connection that began without chat, a
relay that has none) and the next step, stands over the Esc menu too, and has a button for the multiplayer window when that
is closed. It follows what you do, and turns into the chat as soon as there is one. A relay without chat is also told of
once in a run, when you connect with Chat on. Closing what it says then does not hide the chat of another relay,
and turning Chat on brings back a chat that was hidden, also when it starts only with a later connection.

- **The window** stands at the bottom left and can be moved. Press **/** (or L, N or B, when another mod has it; the window
  names the key) or "Write" to write. The / you press stands in the field already, so `/block Yuna` can be typed right on: a
  line that begins with a slash is a command and is never said to anybody. To say something, take the slash out, or open the
  field with "Write". Enter sends; an empty line, or a slash alone, closes the field. Enter does not open
  it, since it is the game's own Confirm. After Esc the field stays there without the keys. Esc › Mods ›
  Multiplayer, "Show the chat window", hides it and brings it back; the box is ticked while there is a window. In battles,
  cutscenes and talks the window is away and the key does nothing; a line you had begun is there when you open the field
  again.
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

## Shared battles: Co-op and Fiend Master

The lobby offers Co-op rooms where `ffxu.battle_sync` (mod API 61) has **both parity rules**, and Fiend Master rooms where it
has **fiend seats** too: this FFXU has both. Of those in the room who play FFXU everybody has to have the same version of these
rules and the same battle data, or nothing is shared and the room is told whose game it is. Who plays the desktop mod or the web
version is welcome too: see the next section.

- **The host's battles are everybody's.** A battle that begins in the host's game begins in every game, on the host's
  save. A guest's own save is put away first and is back afterwards, with the gil, items and AP of a win. Each player
  commands their own characters, or with "Take turns" all of them in turn: every menu that opens for the party is the next
  player's, the second one after a Switch too. A turn has a time limit (the room's setting, 45 s); who does not choose in time
  acts on instinct.
- **The host may play for who does not answer.** FFXU's host takes a silent player's characters for the rest of the battle. A
  desktop host plays single turns for them instead, and FFXU takes those commands too: the first command for a turn counts in every
  game, and a player whose menu closes for it is told that the host played. Should that character get a second menu in the same
  turn, the host answers it too.
- **The games are compared** at every turn. When two differ the players are told, and the host's result counts.
- **Auto-battle mods step aside by themselves.** While battles are shared F4 is the game's own auto-battle. A mod that plays it,
  the bundled "Smarter Autobattle" too, pauses when the sharing begins and goes on when it ends: nothing has to be switched off
  in Settings › Mods. File mods, the enemy editor's changes and Supercharge are in the way: no battle is shared while one is in
  use, and the room says which.
- **When the host goes** in the middle of a battle everybody plays it on alone: nobody can take a battle over yet. The next one
  is shared again, with the new host.
- **Who plays the fiends**: whoever presses "Play the fiends" in the room (SetState's role 1). The members' cards and the row
  "Fiends" show it. Several share them, slot by slot. When everybody wants them the host plays the party; when nobody does,
  the fiends act on their own, as in Co-op. A wish that changes during a battle counts from the next one. (Players of other
  games have no such button: see the next section.)
- **A fiend's turn**: its player gets a window with its moves (MP, reach; a grey one cannot be used now) and, for the picked
  one, its targets. While the pointer is over the window the number keys pick too, and Backspace goes back. "Act on instinct"
  leaves the choice to the fiend. So does a turn whose time is up, a fiend with nothing to choose from, and a move that the
  game does not take: a fiend never holds a battle up.
- **When its player goes** (leaves, is removed, falls silent) the fiends act on their own, whoever else plays fiends. What the
  player chose before that is still played, in every game; from then on the host's game says for each of their turns that they
  do, and the others wait for that word.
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

## Shared battles with the desktop mod's and the web version's players

A Co-op or Fiend Master room may have both in it, whoever hosts. Nobody is sent away, and nobody leaves, for playing
another game.

- **Who plays what.** FFXU's players know each other by their announce (channel 0xF0). Whose first Pose comes without one
  plays another game. A host waits for a newcomer's first word for up to 5 seconds, and shares no battle meanwhile.
- **By which rules.** As the desktop mod's host does it (its `Session.ParityRules`): a battle has the rules that every
  game in the room knows, by the capability bytes of their Poses, who watches too. All of today's know both parity rules
  and the hash without cues (0x83 in the Start). With an older one in the room they are fewer: 0x03, 0x01, or none, and
  then the games may well drift apart, which the hashes tell. Who has sent no Pose after those 5 seconds counts as one
  without any. A guest plays by whatever of these the host's Start says.
- **Who has the fiends.** The other games have no button to ask for them. So where nobody asked, FFXU's host gives them to
  the first of those players whose game says that it can play them (or the one whom the room's `fiend_master` names), and
  a host of another game always gives them to one player, with the whole party for itself. Among FFXU's players nobody is
  made to.
- **What is played otherwise** as soon as one player in a battle plays another game (`alike` in `lib/battle.lua`; who only
  watches does not count):
  - *Wakka's reels.* The other games take no result of Attack, Status or Aurochs Reels, whose first spin the game leaves
    empty. So FFXU neither takes nor sends one then. But the game of the player who spun has played it already, while all
    others wait and count a miss: **with any of those three the games go apart**, which the hashes tell, and the host's
    result counts. It is the same among the desktop mod's own players. Element Reels count as ever.
  - *A second menu in one turn* of the same character (a Switch out and in again) is the host's to answer, with the
    instinct.
  - *When the host goes*, the others go on with the next host, and FFXU cannot: it plays on alone, and tells them so, so
    that they do not wait for its characters.
- **What is not the same, and known:**
  - *A Game Over.* An FFXU host says that the battle is over once its player has closed the Game Over screen, a desktop
    host as the screen appears: with FFXU as the host the others wait until then. Such an End has no save to compare (hash
    0). In a Fiend Master room the desktop mod never has a Game Over, while FFXU and the web version go by the Start's
    rule for it, which hosts set only for the story battles that may be lost: so a lost Fiend Master battle ends in two
    ways there.
  - *Waiting for Go.* A guest asks to be let go when the host's Go has not come 120 seconds after the Start; FFXU itself
    ends the wait at 300. That can come first when the link was lost or the host changed meanwhile, since those stop the
    mod's clock: then the others hear "left the battle" in place of the question.
  - *The battle data* cannot be compared: the other games do not say by what data they play. File mods of either side that
    change battles show only as games that drift apart.
  - *Not played with FFXU in the room*, since it does not claim them: latecomers and their cry (Rally), pursuers, the full
    party, taking over for who is away. The other games' hosts leave them out by themselves.
  - *Duels* are played with all of them (see the next section). One between two others is not ours: its Start is declined
    when the room's host is the challenger, and passed over otherwise.

## Duels

Two players of a room fight each other, three characters against three, in a normal battle on the Calm Lands duel ground.
Nothing is won or lost by it, and what is used up comes back.

- **To challenge somebody**: open the multiplayer window in a room; "Duels" is beside it. Pick the fair grounds, then press
  Challenge beside a name. Where that is grey a line says why: the other's game cannot duel, they take no duels right now, they
  are in a battle, or busy with a menu, a scene or a talk. The list scrolls by itself in a full room. The other has 20 seconds to
  accept. "Accept duel challenges" off keeps others from asking you; you can still ask them.
- **Who can duel whom**: anybody in Wander and Fiend Master rooms. In a Co-op room only the host can, with any guest. Nobody who
  watches. Each player duels with their own save, so not while a borrowed one is loaded, and only from free roam.
- **Fair grounds** is the sphere level both teams are cut to for this duel: off, 30, 50 (as it is at first), 70 or 100. Who is
  below it fights as built. Saves are never changed.
- **The draft**: the challenger picks, then the other twice, the challenger twice, the other once. A character that either side
  picks is gone for both. Each pick has 15 seconds; then your front line is picked for you. "Pass" leaves a place empty: the
  team fights with one less.
- **Before the fight** both teams are shown with the figures they will fight with. It starts 3 seconds after both pressed Fight.
- **The fight**: who picked a character commands it, and plays its Overdrives. The room's time for a turn counts here too: who
  lets it run out acts on instinct. Both teams use the challenger's items. There are no aeons, no Switch and no auto-battle
  (F4 and the mods that play one step aside).
- **Auto-Life** counts between two players of FFXU: a team whose last one falls with it fights on. Against the desktop mod, the web
  version or an older FFXU, whose games know no such rule, the duel is over when the last one falls.
- **Forfeit**, in the little window of the fight, pressed twice, loses the duel; so do Flee, leaving the room and a game that
  falls silent for two turns' time, or that floods the other's (more than 120 messages of the battle in 8 seconds, also before the
  fight began: then it loses as it begins). Before both games have loaded it is no loss: the duel is called off.
- **Afterwards** your own save is back as it was, whoever won: HP, MP, items, gear, gil and place. A card says who won.
- In a room of shared battles the others play on by themselves meanwhile, and sharing goes on when the duel is over.

How it is done: `lib/duels.lua` agrees on the duel on channel 9, by the desktop mod's rules: challenge, draft, both teams'
records, both yeses. `lib/duel_fight.lua` carries its battle on channel 3: the challenger's Start, a Ready of each, the
challenger's Go, which counts for both when the relay brings it back, then commands, hashes, Overdrive results and Dropped. FFXU
fights and judges it (`ffxu.battle_sync`, mod API 73). There is no End, and no saves are compared. Both games compare their
hashes at every turn; when they part the window says so, and the duel is played on.

## Visible fiends

In a room whose settings ask for them (`overworld_fiends`), the random battles walk about as fiends, the same ones for
every player: the host's game moves them and tells the others (channel 4). Who touches one has the battle: in a Wander room
alone, in a room of shared battles the host's is everybody's. Nobody has random battles meanwhile.

- They need every player's game to be able to do it, and the host's to know the room's battles. Else each has random battles.
- The lobby has no switch for the setting yet: a desktop host's room brings it.
- FFXU's one shared battle is held for as long as they walk, so a mod that plays the auto-battle (the bundled "Smarter
  Autobattle" too) steps aside until they are gone, and goes on by itself then.

## Others' scenes, and walking as somebody else

- **Scenes** (channel 7): while a member's game plays a scene in the room you stand in, the people of your own room play it
  for you. Your story does not move, and everybody is given back when it ends.
- **Walk as somebody** (`Y`, or `=`): your character is hidden and the person beside you walks where you do; the key again ends it.
  The others see the same person of their own game walk.

## Playing with the desktop mod's players: the rules this mod keeps

- It creates and joins **Wander** rooms, and where FFXU can share battles **Co-op** and **Fiend Master** rooms (above), whoever
  made them. Hunt rooms are listed in grey; a line under the list says that they need a later version of the mod. A shared room
  that FFXU makes has `[FFXU]` at the end of its name: an FFXU from before this version joins only those from the list.
- It claims in its Poses what is said above, and nothing it cannot do.
- It drops channel 10 (blitzball duels) unread and sends nothing on it. Channel 9 (duels) is heard while this game can fight one,
  and channel 3 (battles) in a room of shared battles; in any other only for a duel of ours, and only from the two who fight it.
- Another player's duel in a room of shared battles is not ours to play: when the room's host is its challenger we answer its
  Start with Dropped 10, and any other's we pass over.
- FFXU's own channel is 0xF0: each FFXU member sends one sticky announce there after joining, before its first Pose ("FFXU",
  u8 version, u8 n and n feature names, u8 length and a data hash: what this FFXU can share, and the digest of its battle
  data). Other clients ignore it, and nobody has to send one. Version 2 names shared battles "coop2": they go by the desktop
  mod's rules since then. An FFXU from before says "coop" and played some turns otherwise, so neither shares a battle with the
  other, and the room says why.
- A room of a mode this FFXU cannot play is left **at once**, before the announce: a code can lead into one, and a host may turn
  a room into one. An FFXU from before this version leaves a room of shared battles after 5 seconds when somebody in it has not
  announced FFXU; this one stays.
- What others send is bounded a frame. The mod may be stopped after 20,000 steps in one call, and each of its six frame
  handlers has that budget for itself. The most seen: the core 18,800, with everything on at once (chat, marks, the host's role
  on offer, a room of 16 and a shared battle of Overdrives) and one member flooding it; visible fiends and Hunt 11,200,
  blitzball duels 16,800, duels with their battle 11,700, their windows 10,200 (in a room of 16), scenes and Possess 15,100. The
  tests hold each to 18,000, and the core with everything on to 18,800: floods in rooms of 8 and of 16, with chat and without, in
  and out of battles, a whole room walking through a door together, and a full room left and joined again. Of what waits to be
  read, only a member's newest update, link state and announce count, and only the room's newest settings and table of pings: a
  game that stood still for two minutes comes back to its room.
- **One** member sending all the relay allows (300 messages and 1 MiB a second) does not fill the link's inbox at 15
  frames a second or more, also with everything on at once (chat, marks, the host's role on offer, a room of 16 and a shared
  battle of Overdrives). At 10 it does not either while less is on: not even while the others walk (tested for 55 s, 8 members
  at 20 Poses a second each and 16 at 15) or say all the relay lets them (15 Poses each). **Below 15 with everything on in a
  full room it can**: at 10 the battle may not begin, and after some 40 s the link closes with "inbox full" and the player is
  out of the room. So it can at 10 in a room of 16 while this player sends a long `/dm` every few seconds, at under 10 in any
  case, and when **several** members do it at once. This version cannot remove a member, even as the host.
- After a link's long silence all that waited comes at once. Of each player's Overdrive results four are looked at in a frame,
  and those that can still count wait for the next ones, in their order.
- In a room, a message over 8 KiB is dropped unread and counted, but for a battle's Start; so is a relay longer than its
  channel's own limit. Outside a room it is one over 128 KiB (some 900 long-named rooms).
- During a flood the window is drawn once a second instead of five times.
- The relay does not say which message it dropped for its rate ("too fast"). When it says so within 3 seconds of the
  announce, the announce goes out again a second later.

## Not there yet

- **Hunt** (`lib/hunt.lua`), **blitzball duels** (`lib/blitz.lua`, channel 10) and **Rally** (`lib/rally.lua`) are written and tested
  over made-up games, but cannot be played. Hunt rooms are not joined. The two others wait for calls that no FFXU has, so
  nothing of them is claimed or sent.
- Duels of one character, duels for stakes, and a rematch button.
- Watching a room as a spectator, handing the host's role on, removing members and changing a room's settings as its host.

## Files

- `main.lua` joins the parts, pumps the link and keeps the core's frame. `lib/extras.lua` joins those that have a frame handler
  of their own.
- **The room**: `lib/proto.lua` the messages, `lib/room.lua` the room, `lib/handover.lua` who hosts, `lib/ffxu_announce.lua`
  channel 0xF0, `lib/lobby.lua` the window.
- **Who is where**: `lib/pose.lua`, `lib/avatars.lua` the figures, `lib/place.lua` the places' names, `lib/marks.lua` arrows, pings
  and waypoints, `lib/follow.lua` following the host, `lib/quiet.lua` the one owner of "no random battles".
- **Chat**: `lib/chat.lua` its messages and what was said, `lib/chat_ui.lua` its window, `lib/ink.lua` colours one can read,
  `lib/regions.lua` the regions of Spira.
- **Shared battles**: `lib/battle.lua` the rules, `lib/battle_proto.lua` their messages, `lib/seats.lua` and `lib/turns.lua` who
  commands whom and when, `lib/fiend_master.lua` and `lib/fiend_ui.lua` the fiends' players, `lib/battle_hud.lua` the battle's
  window, `lib/overdrive.lua`, `lib/rally.lua`.
- **Duels**: `lib/duels.lua` from the challenge to both yeses, `lib/duel_fight.lua` their battle, `lib/duel_ui.lua` the windows.
- **Beside the core**: `lib/fiends.lua`, `lib/hunt.lua`, `lib/scene_mirror.lua`, `lib/possess.lua`, `lib/blitz.lua`.

Tests: the EditMode classes `Multiplayer*Tests`. `tools/tests/net_relay_tests.sh Multiplayer` runs them all with a real relay on
this machine; the `FFXU_TEST_*_VECTORS` variables name the relay's and the desktop mod's shared vectors. `tools/mp-pair.sh`
plays live on this machine's own relay: `--bot` and `--two` in a Wander room, `--coop` and `--fiends` a whole shared battle of
two players whose games are compared at every turn, `--two --duel` two duels of theirs. `tools/tests/mp_cross_smoke.sh
--with-ffxu --room coop` has the web version's own code in the other seat, and `--with-ffxu --duel` has it agree on duels with a
live FFXU.
