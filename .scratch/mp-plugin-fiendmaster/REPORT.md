ready 9e85f5b1b8af098fa689df0e1d237e0dffa44a66

# mp-plugin-fiendmaster: some players command the party, others the fiends (stage 2, M3)

A Fiend Master battle works from the lobby's button to its end between made-up games in EditMode tests. **No two real games
have played one**, and players cannot reach it yet: like Co-op it needs B611 and ParityV2 merged. `mod.toml` is unchanged:
`api = 60`, `enabled = false`.

## What is there (`mods/multiplayer/`)

| File | What it does |
| --- | --- |
| `lib/fiend_master.lua` (new) | who gets the fiends, by each member's role |
| `lib/fiend_ui.lua` (new) | the window a fiend's player chooses in: moves, targets, time |
| `lib/seats.lua` | seats for monsters (slots 0x14 to 0x1B), and who inherits them |
| `lib/battle.lua` | a fiend's turn, its choice or instinct, a master who goes |
| `lib/lobby.lua`, `main.lua`, `lib/battle_hud.lua` | the mode, "Play the fiends", the fiends' row, frame prices |
| `lib/battle_proto.lua`, `lib/ffxu_announce.lua`, `lib/pose.lua`, `lib/room.lua` | who can play it; Pose bit 0x10 |

`Runtime/`, `native/`, `lib/chat*.lua` and `lib/marks.lua` are untouched.

## Tests

- `tools/unity.sh check`: exit 0.
- `check-test-filter.py`: exit 0. `check-privacy.py`: clean.
- `tools/unity.sh test EditMode` with the brief's filter, at the commit above: exit 0, 662 total, 657 passed, **0 failed**, 5
  skipped.
- The skipped ones need files or a relay binary named by an environment variable.
- **The fiend and co-op tests over B611's own built `battle_sync`** (fc99177cd, its C# over its fake native game; a scratch run
  outside Unity, ParityV2 pretended, without the flood tests): 286 passed, 4 failed, 2 skipped. The four do not fit that
  setup: it has no move names (that test passed with the names it has), its fake game never judges a command (two tests),
  and it reads only a real Start (one).

## Steps in a frame

A mod is never stopped under 20,000 steps; the tests allow 18,000.

| Load, a full room of 16 | Worst frame |
| --- | --- |
| fiend floods, all three players walking, picker and lobby open or shut | 17,611 |
| the co-op lane's battle floods, as committed | 16,962 |
| the lobby's own floods (`MultiplayerModTests`) | 17,952 (17,951 before this lane) |

**The margin is still small.** The co-op lane's own floods had nobody walking. With everybody walking, that lane's code goes
over 18,000 (up to 18,650); now the worst is 17,824 (scratch runs outside Unity, at 10 and 30 frames a second).

## Faults found and mended on the way

- The lobby's window and kept poses cost more in a battle room than was set aside. That was so in Co-op too.
- With much to read, our own player's choice was taken a frame late, and with Take Turns that player dropped out.
- A press on the picker in the frame after its turn was over stopped the mod.

## Choices to know about

- **A departed master's fiends** are `"ai"`, as the brief asks, except one whose master had already chosen for it: that one is
  `"host"` until the choice is played. With `"ai"` the game never asks for the choice, and a game that was behind split from
  one that was ahead.
- When everybody wants the fiends, the host plays the party.
- Fiends go slot by slot to several masters. A master who goes is replaced by another master, else by nobody.
- A game that refuses even the instinct for its own fiend is asked again for 5 s and then leaves the shared battle.
- A role that changes during a battle counts from the next one.
- The room setting `fiend_master` (the desktop mod's pinned player) is not read: only the players' own wish counts.

## Merging

Probed with `git merge-tree`, not merged or run:

| Lane | Result |
| --- | --- |
| `mp-plugin-chat` 143a477af | no conflict |
| `mp-plugin-host` 904e1cce9 | no conflict |
| `mp-plugin-marks` 5580a52e0 | 3 conflicts in `main.lua`, 2 in `lib/room.lua`. **The co-op lane alone conflicts in the same five places** |

- **marks needs a merge by hand, best done by one of the two lanes** (it changed while this report was written):
  - It drops every relay over `room.longest` (512 bytes) unread. **A battle's Start is longer**, so in a room that shares
    battles Starts must still reach `battle:set_aside` (over 8 KiB) and `room:skim` (up to 8 KiB), or no battle is shared.
  - In `room:skim` keep both: its two kinds on an opened channel, and `room:listen`'s look at channel 3.
  - Of the prices keep this lane's block, and take its price for a MemberJoined (275) into it.
  - In the frame handler keep the battle's part, and its `backlog` in the line after it (`local less = ...`).
- `costs()` and `TAKE` are set by `battle.opened`, below the function chat changes. marks sets `TAKE` to 62 for Wander rooms;
  battle rooms keep 128.
- **Measure the floods again after every merge:** each lane adds work to the same frame.
- **B611 and B612:** `api = 61` or later and `shared_battle = true` in `mod.toml`, and `parity2 = true` in
  `ModHost.Api61.cs`, with ParityV2 in `KnownRules` and `ArmRules`. `fiend_seats` is true there already.
- **mp-plugin-host:** `fiend_capable` there means the overworld's fiends, so it stays false. As with Co-op, a host change ends
  the shared battle.

## Not verified

- A battle between two real games, or anything over a real relay.
- How the picker looks in a running game: its contents are tested, its look is not. It has no pad control, since mod windows
  have no pad cursor: mouse, or number keys while the pointer is over it.
- Real fiends: bosses with scripted turns, and a fiend with two menu points in one turn (only made up here).
- At 10 frames a second under a flood a turn takes seconds, in Co-op too, and a player far behind can be taken for silent.

Left in `.scratch/mp-plugin-fiendmaster/` (not in git): the quick runner, and the patches, scripts and logs behind the
figures above.
