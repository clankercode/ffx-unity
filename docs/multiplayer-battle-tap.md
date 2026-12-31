# Multiplayer: the battle tap

The battle tap watches the battles FFXU plays at the same points as the desktop multiplayer mod. It is what a shared
battle, or a replay of a desktop recording, is checked with. It only reads the game: it never changes a battle, sends
nothing, and is off by default.

Code: `native/ffx-unity-core/src/battle_sync.rs`, exports in `src/abi/battle_sync.rs`, C# in
`Assets/FFXU/Interop/FfxGame.BattleSync.cs`. The protocol is the desktop mod's `docs/design.md`.

## What is captured, and when

| What | The game's function | Moment |
|---|---|---|
| Start: seed and save block | `MsBattleExe` `0x00781020`, mode 0 | before it runs, since it draws random numbers and writes the save |
| Start: label and first strike | the same | after it ran |
| Turn: number, actor, state hash | `MsRegistInputCue` `0x007b2430` | right after it accepted the cue (it returned non-zero) |
| Menu point: actor | `TOSetBtlActiveChr` `0x0089bb10` | after it opened a command window |
| End: result | `AtelBattleEndCallback` `0x00861160` | before it gives the field back; after a game over, once the player dismissed its screen |
| End: save hash | the same | after it ran, since it writes how the battle ended into the save (`+0xd0`); before the results pay anything |

- **Seed:** the 68 `brnd` words at `0x01135ee0`, `rnd`'s two words at `0x00c42200`, and `g_BtlRandFixed` (u16) at
  `0x01136410`. As bytes that is the protocol's 282-byte SeedBlock, little-endian, in that order.
- **Save block:** 0x68C0 bytes at `0x0112ca90`. It is a player's save: never log it or commit it.
- **Label:** `map << 16 | formation`, from `MsBattleGetNum`. First strike is the i8 at `0x0112a923`: -1 none, 1 the
  party, 2 the monsters.
- **Turns** count accepted cues, the battle's first being turn 1. A refused cue (the queue is full) is no turn.
  They are always counted so, as under ParityV1, whatever rules the tap was armed with. The desktop mod counts every
  call when ParityV1 is off: compared with such a recording, every turn after a refused cue is one behind.
- **Results** are the protocol's: 1 victory, 2 escape, 3 defeat, 4 aborted, 0 unknown. The game's own end kinds map to
  them as 2 and 4 victory (4: every monster left or was removed), 3 and 5 escape, 1 defeat, anything else aborted.
- **The save hash** is the one the protocol's End carries (the desktop mod's `save_hash`): FNV-1a 32 of the live save block's
  bytes 0 to 0xBB and 0xC0 to 0x3D0B in one go. Left out are the play time (`+0xBC`, u32), which runs by each game's own
  clock, and all from the config word on: names, gil and items. An End event has it in `point`. It is 0 for a game over,
  which leaves no save to compare, and for an aborted or unknown end; a battle that the story wants lost has one.

**A load from a battle is aborted, not an escape.** FFXU leaves the battle first, through the game's own end path and
with a flee's end kind (`ffxu_request_battle_leave`: 3; `ffxu_request_battle_force_end`: 5). The tap notes that a load
did it and reports aborted, keeping the game's end kind in `b`. So `b` alone does not tell a load from a flee; the
result does. A leave the game refuses, or a flee already under way when the load asks, changes nothing.

A battle can also stop without the end callback, when another battle starts over it. The tap then reports it as aborted
(end kind 0) at the first frame boundary that finds no battle, or at the next start. If the tap is disarmed in a battle,
that battle's end is reported as unknown.

**A game over is reported late.** The end comes when the field takes over, so only after the player dismissed the Game
Over screen; until then the tap says the battle runs. A shared battle that must know the outcome at once has to read it
when the game decides it (`g_BtlEndForced`, `g_BtlEndKind`): that is for mp-battle-drive.

Arming takes effect at the next battle's start, so a battle is tapped whole or not at all. A battle that is just
starting when the tap is armed or disarmed is not tapped.

## The state hash

FNV-1a 32 (offset basis 2166136261, prime 16777619) over these bytes in this order:

1. For each actor slot 0 to 0x1E whose byte `+0xDD2` is not 0, these parts of its 0xF90-byte record. The records start
   at the pointer held at `0x011334d4`.

   | Offset | Bytes | What |
   |---|---|---|
   | `0x00E` | 2 | character id |
   | `0x594` | 8 | max HP, max MP |
   | `0x5BC` | 2 | overdrive gauge |
   | `0x5D0` | 8 | HP, MP |
   | `0x606` | 18 | statuses and their counters |
   | `0x65C` | 8 | CTB wait and delay, Cheer to Jinx |
   | `0xDC8` | 1 | in the battle |
   | `0xDCC` | 3 | KO, escaped, stone |

2. `g_BtlRandFixed`, 2 bytes, little-endian.
3. The count of queued commands, 1 byte at `0x0112bde1`. Left out when the rules byte has HashNoCues (`0x80`).
4. The monsters' private random stream, 4 bytes, little-endian. Only when the rules have both ParityV1 (`0x01`) and
   ParityV2 (`0x02`), see [ParityV2](#parityv2-the-monsters-private-stream).

The moment matters as much as the bytes: the desktop mod hashes right after the cue is accepted, and so does the tap.
Later in the same update hashed bytes can change. In the live test they do on every monster's turn: the monster's own
command joins the queue, so the count of queued commands is one higher by the end of the update. The caller can also
raise an overdrive gauge.

Arming refuses duel rules (`0x20`), whose hash covers more than the battle's state, and ParityV2 without ParityV1. A duel is
started whole instead, with its teams and bags, and then hashed under its own rules
([multiplayer-duel-engine.md](multiplayer-duel-engine.md)).
Refusing is deliberate: the tap never reports a hash that is quietly wrong.

## Reading it from C#

- `FfxGame.ArmBattleSync(on, rules)` arms or disarms.
- `FfxGame.ReadBattleSyncEvents(after, buffer, out lost)` copies the events after a sequence number into your buffer.
  Poll with the last `Seq` you saw. The native side keeps the newest 1024 events; `lost` counts what you missed.
- `FfxGame.TryBattleSyncStart(out start, block)` gives the newest battle's seed, label and (optionally) save block.
- `FfxGame.BattleSync()` says whether the tap is armed and running, and the newest turn.

There is no Lua call yet: that is the lane mp-battle-api.

## Recording and comparing

`--battle-tap-record=PATH`, or `FFXU_BATTLE_TAP_RECORD=PATH`, arms the tap when the game starts (rules byte 0) and
writes every tapped battle to a new file, one JSON object a line, each line as it happens.

**A recording holds a save block.** The file must not exist yet, its folder must, and a path inside a git work tree is
refused. Keep recordings in the run folder and delete them afterwards.

It is a debug switch, not for play. The game's thread packs the save block and writes each line itself, so a slow disk
slows the game; it does not hold up who polls the tap. A recording stops, with one line in the log, before it would pass
64 MiB. The tap goes on without it.

| `kind` | Fields |
|---|---|
| `start` | `version` (1), `battle`, `update`, `scene`, `first_strike`, `encounter` (two bytes), `rules`, `seed` (282 bytes, hex), `seed_digest`, `block` (raw deflate of the save block, hex), `block_len`, `block_digest` |
| `turn` | `battle`, `update`, `turn`, `actor`, `hash`, `state` (the bytes that were hashed, hex) |
| `menu` | `battle`, `update`, `turn` (the newest accepted), `actor` |
| `refused` | `battle`, `update`, `turn`, `why` (a driven start that became no battle, see Drive) |
| `ready` | `battle`, `update`, `turn` (a held battle is loaded and waits, see Drive) |
| `point` | `battle`, `update`, `turn`, `actor`, `owner`, `point` (its number; a turn needs a command, see Drive) |
| `command` | `battle`, `update`, `turn`, `actor`, `from` (`menu`, `queue` or `here`), `taken`, `gil`, `block` (0x48 bytes, hex), `point` (0 in a battle that is not shared; see Drive) |
| `unfit` | `battle`, `update`, `turn`, `actor`, `why`, `point` (a command that was not used, see Drive) |
| `began` | `battle`, `update`, `turn`, `seed_digest` (the seed it begins with), `restored`, `before_go` |
| `abandoned` | `battle`, `update`, `turn` (a held battle was left here, see Drive) |
| `end` | `battle`, `update`, `turn` (the last), `result`, `end_kind` (the game's own), `game_over`, `save_hash` (null for none) |

Hashes and digests are 8 lower-case hex digits; digests are FNV-1a 32 too. `update` is this run's own game update: it
can differ between two runs of the same battle, even on one machine, so do not compare it. Two recordings of the same
battle agree when their `turn` lines have equal `turn`, `actor` and `hash`:

    jq -c 'select(.kind=="turn") | [.turn,.actor,.hash]' a.jsonl > a.turns
    jq -c 'select(.kind=="turn") | [.turn,.actor,.hash]' b.jsonl > b.turns
    cmp a.turns b.turns

The first line that differs names the turn the two games split at. Its `state` says in which field: for each slot with an
actor, in order, the slot's number (1 byte) and its 50 hashed bytes as the state hash lists them, then `rand_fixed` (2)
and the command cue's count (1, there even when the rules leave it out of the hash). In a battle with the monsters'
private stream its word follows (4, little-endian). A duel's `state` goes on with the 8 stat bytes of every live actor in
the order of the slots, and one byte for the team that left (0 A, 1 B, 3 nobody). The two bags that are hashed between
those are not in it, as they are the same every turn: A's is in the start's `block`, B's came with the duel
([the hash of a duel's turn](multiplayer-duel-engine.md#the-hash-of-a-turn)).

## Tests

- `tools/native.sh test linux --lib -- battle_sync`: the hash, the ring, the hooks and the recorder on a test game. With
  `FFXU_MP_VECTORS` set to the folder of the multiplayer project's `*-vectors.json` it also checks the published hash
  vectors (20 of them); without it that test is skipped.
- `tools/native.sh test linux --test battle_sync_live -- --nocapture`: the real game, developer save 7 and battle 6 on
  the virtual clock. Needs `FFX_GAME_DIR`. It records the whole battle twice, played by the auto-battle, and compares:
  13 turns each, all equal (2026-12-23). Every hash is worked out again from the parked game's memory, and a battle is
  left both ways a load leaves one. The recordings go to `FFXU_XLEFT_DIR`, or the temporary folder without it, and are
  deleted at the end.
- `tools/native.sh test linux --test fast_paths_battle_ab -- --nocapture`: with the tap compiled in and disarmed, a
  battle plays the same events as before it existed.

## Drive

Driving is the other half: this game starts and plays a battle that another game started. It needs the tap armed, and
nothing here acts until a start is asked for. Code: `native/ffx-unity-core/src/battle_sync/drive.rs`.

### Starting a battle

`ffxu_battle_sync_drive_start(g, start, block, block_len, keep)` takes a start as the tap reports it, and the save block
to play it on. At the next frame boundary, in this order:

1. The block is written over the live save block. `keep` names what stays the player's: the config word (1; its sphere
   grid kind, bits 14 and 15, always follows the block) and the names (2). Without a block the live one is played on.
2. `eiAbmParaGet` `0x00a54860` rebuilds what the game derives from a save, and the block is written again, since the
   rebuild writes into it.
3. The first strike is forced and `MsBattleLabelExe` `0x00781c90` asked for the battle. It answers -1 whether it took
   it or not; `g_BtlExe` 2 says it did.
4. When the game starts that battle (`MsBattleExe`), the start's seed is written before the game's function runs, and
   before the tap reads it. That battle is hashed under the start's rules.
5. The forced first strike as it was before is put back once the load has read ours, or when the start fails.

Disarming cancels a start whose frame boundary has not come. If the tap is armed again and another battle is asked for
before that boundary, only the newer one is played: the cancelled one writes nothing and no `REFUSED` is told for it.

**The player's own save block is not kept here.** That is the save borrow's business, and no start gets past its frame
boundary without one (lane mp-battle-api): the borrow must be held, have had no battle yet and not be asked to end. The
check is on the game's thread, right before the first write, so no caller can go around it. Ask for the borrow, wait until
`ffxu_save_borrow_state` is 1, then ask for the start. A start without a block plays on the live one, which is then the
borrowed one.

It answers 0 when accepted, else why not. An accepted start can still fail, and then a `REFUSED` event says why:

| Code | Why |
|---|---|
| 1 | no game |
| 2 | the tap is not armed |
| 3 | a wrong size, or a value the game cannot take |
| 4 | rules other than ParityV1, ParityV2 (only with ParityV1), NoGameOver and HashNoCues |
| 5 | a battle runs or is asked for |
| 6 | the game takes no battle now (`0x0112ca2c` is 1) |
| 7 | no field, a room change, a menu or a movie: try again later |
| 8 | another driven start waits |
| 9 | the game did not take the battle |
| 10 | the game cancelled it (a room change), or started another battle instead |
| 11 | the player's own save block is not borrowed; nothing was written |
| 12 | the player is in a talk, a cutscene or an event's effect ([begin](#beginning-a-battle-of-this-games-own) only) |

Up to code 9 from the label call the live block and the first strike are as they were. After the game took the request
(9 from `MsBattleExe`, and 10) the block stays: the save borrow puts the player's own back.

**Go/no-go 1: go** (2026-12-23). A recorded battle (developer save 7, battle 6, 13 turns) was started from its recording
alone by a game on developer save 109, whose save differs in 5116 bytes, with other random streams. All 13 turn hashes
were equal, on the virtual clock. Test: `tools/native.sh test linux --test battle_sync_drive -- --nocapture`.

### Beginning a battle of this game's own

`ffxu_battle_sync_begin(g, label, first_strike)` (lane mp-battle-api) asks the game for a battle by its label, on the
player's own save and with the game's own random numbers. A host begins the battle of a visible fiend with it. To the game
it is a random battle: `MsBattleLabelExe(label, 0, 0)`, as the desktop mod calls it for a touched fiend. From there on it is
any battle of this game's own: tapped, held at the barrier under `ffxu_battle_sync_hold(g, 1)`, else played at once.

- The label must be in the game's own encounter tables (`ffxu_battle_label_exists`).
- `first_strike` 1 (the party), 2 (the monsters) or 0 (nobody) is forced as for a driven start, and what was set before is put back the
  same way. With -1 nothing is written, and the game rolls for it.
- **The player must be free to act**, since another player's touch can call for the battle at any moment: no battle, menu,
  movie, pause, room change or screen fade (5, 6, 7), and the control in the player's hands: no message window, cutscene or
  event effect (12). This is looked at when it is asked for, and again at the frame boundary right before the game is asked.
- It is refused (8) while a driven start waits or another player's save is borrowed for one.
- What goes wrong after a 0 is told by a `REFUSED` event, as for a driven start: 5 to 12 from the boundary, 9 when the game
  has no file for the battle, 10 when the game dropped it or started another one.

### The load barrier

A driven battle always waits, loaded and not begun, until `ffxu_battle_sync_go(g)`. After `ffxu_battle_sync_hold(g, 1)`
the battles this game starts itself wait too, which is what a host needs. A `READY` event says that one waits.

- The wait is the game's own: a load leaves status 0x16 only when `g_BtlReadHold` `0x0112ca64` is 0, and it is set again
  before every step of the load (`MsBtlReadManage` `0x00783020`).
- Go may come early, from an accepted start on. Under ParityV1 a load that has not come to 0x16 by then still stops
  there, so that it cannot run past the next step.
- Under ParityV1 the start's seed is written back right before the step that begins the battle. Whatever the load drew,
  in 20 updates or 600, is undone. The game's other reasons to wait there (the debug wait, the message window, a sound
  transfer, an actor still loading) are read, never called: the game's own check writes.
- `BEGAN` tells that moment: the digest of the seed the battle begins with, whether it was restored, and whether it
  began before Go, which means that something else dropped the hold.
- At Go the game's "a lost battle is no game over" bit (0x200 at `0x01326b48`) is made what a driven start's NoGameOver
  rule (0x40) says. A battle of this game's own keeps its bit, and its start carries the rule when the story set it.
- **There is no time limit here.** Whoever holds a battle must let it go. Disarming does too: the battle then begins by
  itself, with nothing restored.

**A held battle can always be left.** The game ends no battle that has not begun, so a load used to wait at the barrier
for a host who may be gone. Now an ask to leave (`ffxu_request_battle_leave`, `ffxu_request_battle_force_end`; a load and
the title ask them first) lets the battle go by itself:

- The sharing ends, the hold is not set again, and an `ABANDONED` event tells the mod. A mod should tell the other games.
- The battle begins as the game's own, and the next ask ends it. Its `END` says aborted.
- A developer save (`ffxu_request_devsave`) asked for in a battle waits until that battle is left, and asks for it
  itself. This holds only while the tap is armed. With the tap off it still loads its room under the running battle, as
  it always has, which can hang the game in any battle; the frontend leaves the battle first.
- In game over it does not wait: only the player ends that screen, which may be never. It is refused at once ("err
  developer save refused: the battle is in game over; dismiss its screen first"), and what was asked after it goes on.
- Stopping the game never waited for the barrier.
- At a waiting menu point the battle has begun, so a leave ends it as any other: no `ABANDONED`, only the `END`.

Tested on the real game, at the barrier and at a waiting menu point: a load of the player's own save, the title, a
developer save, a forced end and a stop. The leave took 27 updates at the barrier and 12 at a menu point; by force alone
136 and 61, since a forced end asks for a battle that has stood still.

Tested on the real game: a host held for 20 updates and a guest held for 600 played all 13 turns with equal hashes
(ParityV1). Without the restore on one of the two sides they split at turn 4, so the rule must be the same on both.

### The menu gate

`ffxu_battle_sync_seats(g, owners, 0x1C)` says who chooses for each actor slot. Seats count only in a shared battle: a
driven one, or one of this game's own that is held. They may change at any time.

| Owner | Party and aeons (0 to 0x11) | Monsters (0x14 to 0x1B) |
|---|---|---|
| 0 game | the player's menu | their own mind |
| 1 local | the player's menu | the turn waits for a command |
| 2 remote | the turn waits | the turn waits |
| 3 host | the turn waits | the turn waits |

- When a turn needs a command, the game calls `TOSetBtlActiveChr` `0x0089bb10` once. A `POINT` event tells the turn, the
  actor, the owner and the menu point's number. If the turn waits, the game's call goes no further, so no window opens.
- **The number** counts how often this actor came to a menu point in this turn, from 1. It is nearly always 1. A Switch
  out and in again makes a second one, and the number tells that from a command that came too late for the first.
- The game never asks again. A waiting turn is looked at anew in every input step (`MsBattleProcess_InputCue`
  `0x00792a90`). When nobody else has it any more, because its seat became local or the game's, the tap was disarmed, or
  the battle is not a shared one now (disarmed and armed again), it is handed back:
  - a party member's or an aeon's turn opens the player's window;
  - a monster's turn gets the plain command, so its own mind chooses. The window never opens for a monster. (With a local
    seat a monster's turn goes on waiting: this player commands it, from their own menu.)
- There is no time limit here either.
- Tested on the real game: a turn waited 1800 updates (60 s of game time), then its seat came to this player and all 13
  turns had the recording's hashes. While it waited no turn was counted, no window opened, and of the random streams
  only `brnd[2]` moved, which the idle camera and motions draw from (what ParityV2 is for).
- **The battle view while a turn waits** (`ffxu_battle_view`): no acting actor, and "list open" (byte 52) stays 1 though
  no window is open, since the game leaves its list level as it was. FFXU's command panel also asks for the window flag
  `0x023cc08c`, so it stays shut. The mods' `BattleMenu` flag (`ModRuntime.cs`) takes "list open" alone as enough, so a
  mod must not read it as "the player can choose now"; use the events.
- Doom, berserk, provoke and confusion never come to the menu point. The game commands those turns itself, and does the
  same in every game of the battle.

### Commands

**Out.** The menu hands its choice to `MsSetBtlCommand(block, gil, flag)` `0x00792d60` in its own record `0x023cc040`.
In every tapped battle such a call becomes a `COMMAND` event, and `ffxu_battle_sync_command(g, seq, &out)` copies its
0x48 bytes and gil (the newest 256 are kept). Commands the game makes itself come in other blocks and are not told.

**In.** `ffxu_battle_sync_submit(g, battle, turn, actor, point, block, 0x48, gil)` queues a command for one menu point:
the actor's `point`-th (from 1) in that turn. A null block is the plain command: the actor, no entry, no gil, which
leaves the choice to the game.

1. At the menu point a queued command wins, whoever has the seat. No window opens.
2. One that comes while the turn waits is given at the next input step.
3. One that comes while the player's window is open, with nothing chosen yet (their time is up), is given too, and the
   window closes with the calls the game's own skip command makes.
4. Once a menu point has its command, whatever was queued for it is gone, and a later one is refused as late.

**Refused at once** (`FFXU_BATTLE_COMMAND_*`), by what needs no game: no shared battle or another battle's number; a
menu point that is over; a block that is not the actor's or has more than 3 entries; a second one for the same menu
point, but for the plain one (next); more than 64 turns or menu points ahead; more than 256 waiting for turns to come.
The running turn's command always has room, so nobody can fill the queue and lock the others out.

**The plain command may wait behind another** for the same menu point, one of them. It is used only when the other is
refused there, at the same moment, with nobody asked again. A game that is behind needs this: it has both a bad command
and the host's plain one before its own menu point, where the games ahead refused the first and played the second. When
the other one is good, the plain one is never used, as in the games ahead, which refused it as late.

**Refused at the menu point** (`src/battle_sync/allow.rs`). The game trusts its menu: a wrong ID or target can hang it,
end it, or spend the party's gil. So the block is checked on the game's thread, against the battle as it is then, before
the game sees it. It is a list of what may be, taken from the menu's own steps; everything else is refused:

- A party member or an aeon: a command it has now, reached the way its menu reaches it (alone, or by the command that
  opens its window), with the MP and the overdrive it takes. An item the party holds, a character in reserve, an aeon
  that can come, a weapon or armor of the actor's own. Gil only for the commands that ask for it, up to what the party
  has (Bribe up to 100,000, as its window).
- What stands in the actor's first list, the first 20 u16 of its 0x478 bytes in `g_BtlItemMem2` (the pointer at
  `0x02310cd8`), unless the battle took it away. A battle's script can write that list itself (natives `0x70f1` and
  `0x70f2`), with commands the actor has not learned. The Magus Sisters' menus are made so, before each of their turns.
- A monster: one entry with a move of its own record (its 16 moves, or the one it makes when berserk).
- Targets: what the target cursor offers for that command, whole groups or sides where it takes them. So only slots that
  are in the battle.
- The bytes the menu never sets must be 0.
- **The same answer in every game.** Only the battle's state and its save block are read, never a setting, the language,
  this game's own menu or its debug switches.
- **A refused command is not replaced.** An `UNFIT` event tells the turn, the actor, the menu point and why
  (`FFXU_BATTLE_UNFIT_*`), in every game alike, and the turn goes on waiting. The host's plain command, which always
  fits, then resolves it, whether it comes after the `UNFIT` or waited behind the refused one. Or another command does:
  the menu point has room again. But only the plain one may be sent before that game's own `UNFIT`: any other is refused
  as a second one while the bad one still waits.
- Who may command whom, and which of two came first, need the seats and the relay's order. The caller checks those.

Limits:

- A monster's script can call moves that its record does not list (304 of the 992 moves in the game's monster scripts,
  of 155 monsters). A player cannot give those. The plain command still lets the monster's own mind use them.
- An overdrive's score (Tidus's timing, Auron's keys, the reels) is made while it plays and is not in its block. The
  desktop protocol sends it by itself (design 3.7). The tap neither takes nor gives one: `ffxu_overdrive_sync_*` does
  (mod API 64). Without it such an overdrive can come out differently in another game.
- **Scan (`0x3032`) stops the battle in each game** until someone at that game presses confirm: what it shows stays up
  until it is dismissed. The press is no command, so nothing here tells it or sends it, and there is no time limit.
  Whoever drives the battle must dismiss it in each game, or tell each player to.

Tested on the real game:

- A battle recorded under ParityV1 was started again from another save, with every party seat remote. Its 9 commands
  came from the recording, half of them long before their turns. All 13 turn hashes and all 9 commands were equal, with
  no menu opened and the auto-battle off.
- Three battles played through the game's own windows by its keys, then replayed the same way from another save, equal
  in every turn: attack (also on a friend), item, Switch, summon, an aeon's attack, spell, shield, overdrive and
  leaving, Kimahri's and Rikku's overdrives, Yuna's with a summon, two spells, gil, weapon, armor, the skip command,
  escape.
- The Magus Sisters, summoned and each commanded once in her own window, then replayed from another save: once with half
  of the commands sent early, once with all of them. No command was refused and every turn was equal.
- A bad command and the plain one behind it, both sent before the battle began: the plain one was played at the menu
  point. A plain one behind every recorded command changed nothing.
- Review 1's five blocks that ended or hung the game are refused, and the battle then comes out as recorded.
- 2,690 random blocks and 2,690 of the menu's with one field changed, over 44 menu points of two battles (party, aeon
  and monsters). None of the random ones was used, 40 of the changed ones were. Both battles went on to their end.

### Fiend seats

The game hands a monster's turn to its own mind when `MsCheckAutoInput(i, actor)` `0x00792120` says so. For a monster
with a seat (1, 2 or 3) in a shared battle the answer is now no, so its turn comes to the menu point as a party member's
does: a `POINT` event, no window, and it waits for a command. The byte the game keeps for this (`+0xdf3`) is not
written, so a later turn of a monster whose seat went back to 0 is its own mind's again. A turn that already waits is
handed back with the plain command, told as a `COMMAND` event from `here`.

- The game's menu has nothing for a monster. Whoever plays it needs their own menu.
- **A fiend whose master left** gets seat 3, not 0, and keeps it to the battle's end. It then still comes to its menu point in
  every game, and the host's plain command, one word for all games, lets the game choose for it.
- Tested on the real game, all monsters seated:
  - Each fiend turn waited (the first for 120 updates) and then got the plain command. All 13 turn hashes were those of
    the battle recorded with the fiends left to themselves, so the detour through the menu point draws nothing.
  - A fiend's own move, read from the command cue in turn 3, was sent back as its command for turn 6 at another actor.
    It hit that actor in turn 6 and the battle went on to its end.
  - A waiting fiend's turn and a waiting party member's, each handed back by a seat of 0 and later by a disarm, or a
    disarm and an arm between two updates, with the auto-battle on and off: every battle went on to its end, and no
    monster ever got the window.
- Not tried: a monster with more than one menu point in a turn, bosses with scripted turns, and moves on the whole party.

### The real clock

Everything above was tested on the virtual clock, where each update is one frame of game time. A player's game runs on
the real clock, whose time step follows the host, and lane B222 saw battles come out differently there under load.

**Go/no-go 2: go** (2026-12-23), for the one battle tried. The replay by commands (ParityV1, save 7, battle 6) was run
six times with both games on the real clock and running freely, on 4 hardware threads shared with 16 busy loops. The
games made 18.6 to 24.5 updates a second instead of 30, and no two runs took the same number of updates. In all six runs
all 13 turn hashes were equal, so there was no split and no field to name.

- This says that the time step did not reach the hashed state in this battle. It does not say so for others: moves that
  draw at a moment set by an animation are the likely ones. For monsters that choose at random, see ParityV2 below.
- `FFXU_BATTLE_DRIVE_REAL_CLOCK=1 tools/native.sh test linux --test battle_sync_drive -- --nocapture --test-threads=1
  a_battle_is_replayed_on_the_real_clock_under_load` runs it again (about 3 minutes). It prints both games turn by turn
  and, at the first split, the fields that differ. Without the variable it is skipped, since its answer is a measurement.

### ParityV2: the monsters' private stream

Most monsters that choose at random ask the script native `Native_Random16` `0x00857680`, which draws from `brnd[2]`. So
do the scripts that play idle motions, move the camera and start banter, and how often those draw follows the picture.
Two games that show the same battle a few frames apart then choose different monster moves. Under ParityV2 the monsters
draw from a word of their own. Code: `native/ffx-unity-core/src/battle_sync/ai_stream.rs`.

**What turns it on.** Rules bit `0x02`, only together with ParityV1 (`0x01`), and only for a battle held at the load
barrier:

- A driven battle has it when its start's rules say so.
- A host arms with both bits **and** calls `ffxu_battle_sync_hold(g, 1)`. A battle that nobody holds has no restore, so
  it gets no stream: its start is told without the rule, and its turns are hashed without it.

**The rule.**

- **Seed:** the start's `brnd[2]`, taken when ParityV1 writes the seed back, right before the battle begins.
- **Step:** the game's own for that word: `x = s * 0x0ebb6bd7 ^ 0x2ba9`, then `s = (x >> 16, signed) + (x << 16)`. The
  draw is `s & 0x7fffffff`, and a script sees its low 16 bits, or `Random(n)` scaled to `0..n`.
- **Who draws there:** only the script worker that takes a monster's turn. Its byte `+0xae` is the file's block in the
  high half and script manager 3 (monster files) in the low half. Its index `+0x2e` is the worker that file names for
  signal `0x3D`, counted through all the files. Every other worker, those of the same file included, keeps `brnd[2]`.
- The workers are looked up once, at the restore, because a monster that falls takes its file with it. Only the
  monsters' slots count as files: the party keeps its weapons' data in the same field (`+0x48`).
- **End:** the stream is part of the shared battle's state and goes with it on every way out: the game's end, a free,
  another battle over it, a disarm, a leave at the barrier, the game stopping.
- **Hash:** each turn's hash ends with the word. It moves only on the monsters' choices.

The hooks sit on `Native_Random` and `Native_Random16`, which get the worker that asked as their first argument (carried
patch `docs/upstream/ffx-rust-battle-hook-routes.patch`). Without a shared battle they read one atomic and go on.

**Measured** (2026-12-24) on the real game with battle `kino01_00` (field 25, group 0, formation 0), where Lamashtu
chooses at random. The host stands in developer save 60 and wins in 31 turns, in which Lamashtu's turns draw 8 times. The
guest stands in save 109 with other random streams and plays the battle from the recording.

| Guest | ParityV2: turns equal | ParityV1 alone: turns equal |
|---|---|---|
| virtual clock, the auto-battle plays the party | 31 of 31 | 6 of 31 |
| the same, `brnd[2]` overwritten before every update | 31 of 31 | 31 of 31, by chance (see below) |
| the same, and the party's commands come from the recording | 31 of 31 | not run |
| the start has another `brnd[2]` | 6 of 31 (the battle's own bytes) | not run |
| real clock, 4 hardware threads shared with 16 busy loops, 3 battles | 31 of 31 each time | 6, 6 and 31 of 31 |

- The split after turn 6 is Lamashtu's first choice. So the monsters really choose at random, and they choose from the
  start's word.
- **Without the rule equal turns are luck.** Lamashtu chooses five times among few moves, so another word can still give
  the same moves. The overwritten ParityV1 guest did that against the host, and split from the same guest left alone.
- On the real clock the games made 2.4 to 3.8 updates a second instead of 30, since other work ran on the machine too.
- One battle and one monster were tried. No desktop game has taken part.

**Tests.** With `FFXU_MP_VECTORS` set, `tools/native.sh test linux --lib -- battle_sync::ai_stream` checks 148 published
draws, 15 workers, 18 cases of who draws, and 10 battle hashes played as turns; without it they say "skipped" and why.
The live test is `tools/native.sh test linux --test battle_sync_ai_stream -- --nocapture --test-threads=1`; its
real-clock part runs only with `FFXU_AI_STREAM_REAL_CLOCK=<times>`.

### In C#

`FfxGame` (`Interop/FfxGame.BattleSync.cs`) wraps each export: `DriveBattle`, `HoldBattleSync`, `GoBattleSync`,
`SeatBattleSync`, `SubmitBattleSync` and `TryBattleSyncCommand`. With an older native library they answer as without a
game.

## The rules of the house

Lane B611 (mp-battle-api), `src/battle_sync/house.rs`. The other games of a shared battle wait for this one and play the
same battle, so while one is shared this game may not run faster, stop or be stronger. `ffxu_battle_sync_enforce(g, 1)`
switches that on. It holds from a shared battle's asking (for a held one of this game's own, from its start) to its end:

- The clock runs at ×1. `ffxu_set_speed` still keeps what was asked for (`ffxu_speed`); `ffxu_speed_running` says 1.
- `ffxu_set_paused(1)` is refused. A pause that is held already lets the game run and holds it again afterwards. The
  game's own pause does not open; one that is open is left alone, as only the game can close it.
- The PC port's speed booster and Supercharge are off, whatever key is pressed.

The booster and Supercharge come back as they were before the battle, and the speed as it was last asked for. A disarm is
enough for that. It is a switch because the tests here step their battles by the pause.

A command that did not fit (`UNFIT`) is answered with the plain one by each game itself (`SharedBattle.cs`), not by the
host's word: every game finds the same at the same menu point, and a word sent by the host could reach a game that is
not there yet, where the menu point still has its first command and the second would be refused.

`ffxu_battle_sync_data_hash(g)` is a digest of the tables a battle plays by: the commands, the monsters' moves, the items
and the auto-abilities. Two games that have different ones (a file mod, another version) play different battles. The
references to text at the start of each record are left out, since only they differ between languages. That was checked
on two languages' command tables, not on the other four tables.

Mods reach all of this through `ffxu.battle_sync` ([modding.md](modding.md), "API version 61").

## Not done here

- **A live battle between two games.** Every test here replays a recording: nothing has gone over a network, and no
  player has sat at either side.
- **The picture of a held battle or a waiting turn.** Not looked at in a real player.
- **Telling the other players that this game knows ParityV2.** `ffxu.battle_sync.supported().parity2` says so to a mod;
  the co-op plugin has to carry it to the others.
- **Replaying a desktop recording.** Lane mp-replay-check. Until it passes, nobody has shown that FFXU and the desktop
  game stay equal for a whole battle; equal hash definitions do not prove that.
