ready 247579a64be7918cca68ec95af106454514a3390

# mp-plugin-coop: the Co-op Party core of the multiplayer mod (stage 2, M2)

Two to four players share a battle: the host's game sends how it starts, then only commands travel, and each game plays the
same battle. It works between made-up games in EditMode tests. **No two real games have played a battle yet**, and players
cannot reach it: it needs the merge of B611 and then ParityV2 (below). `mod.toml` is unchanged: `api = 60`, `enabled = false`.

## Modules (`mods/multiplayer/`)

| File | What it does |
| --- | --- |
| `lib/battle_proto.lua` | the battle channel's messages (channel 3), and who may share a battle |
| `lib/seats.lua` | who commands whom; Take Turns; seats that move |
| `lib/turns.lua` | the battle's clock, the turn timer, the load barrier, the comparison of hashes |
| `lib/battle.lua` | the coordinator: start, barrier, turns, late, silent and gone players, the ways out, flood limits |
| `lib/battle_hud.lua` | the battle's window: whose turn, time, players, in step or not, leave |
| `main.lua`, `lib/lobby.lua` | hooks; Co-op rooms in the lobby, with their tag and Take Turns |
| `lib/room.lua`, `lib/ffxu_announce.lua` | small additions the hooks need. **These two were not on the lane's list** |

`lib/chat*.lua`, `Runtime/` and `native/` are untouched.

## Tests

- `tools/unity.sh check`: exit 0. `tools/unity.sh test EditMode` with
  `Multiplayer|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`: exit 0, 458 total, 456 passed,
  0 failed, 2 skipped. The 2 skipped (`TestRelayBringsTwoLobbiesTogether`, tcp and ws) need a real relay binary.
- `MultiplayerCoopTests`: 204 cases, all passed. Every item failed before its code; the counts are in `impl.txt`, which is
  only in this worktree (`.scratch/mp-plugin-coop/`).
- `check-test-filter.py`: exit 0, all changed test classes are selected. `check-privacy.py`: clean.
- Off by default and no socket: `TheManifestIsOffByDefaultAndAsksForTheNetwork`, `AFreshProfileDoesNotRunItAndOpensNoLink`.
- Outside Unity, not committed: the same coop tests over B611's own built `battle_sync` (7896964d4) with B611's fake native
  game: 202 passed, 0 failed, 2 skipped (the published Starts; and the player's network switch, which that setup cannot
  play). ParityV2 was pretended there. It found a real fault, now fixed: a choice made in the frame the time runs out split
  the games.

## Steps in a frame

A call is never stopped under 20,000 steps; the tests allow 18,000.

| Load | Worst frame |
| --- | --- |
| battle floods, full room of 16, 10 and 30 fps | 17,727 |
| after a stall of 2 or 9 s | 16,583 |
| the lobby's own floods (`MultiplayerModTests`) | 17,951 (17,854 before this lane) |

**The margin is small, not comfortable:** the worst battle flood comes within about 300 steps of the tests' limit, and the
lobby's within 50. The work of a frame is filled up to a fixed limit, so anything new in the frame handler needs its own
price there.

The floods are one member at the relay's limits, 210 poses a second from the others (14 players at 15 a second) and a battle
turn a second. At 260 poses a second, 1 of 60 cases (`all kinds and SetState`, a player, 10 fps) left 239 messages waiting
after 25 s, over the test's 200; the steps stayed under the limit.

## What waits for other lanes

1. **B611 (API 61).** After the merge: `api = 61` or later and `shared_battle = true` in `mod.toml`. The code follows B611 as
   committed in 5506f0f85, which differs from PLAN 2.7 (rules go with `arm`, a numeric `data_hash`, `{ own, point }`). The
   tests keep their own made-up game.
2. **B612 (ParityV2).** Until it is in, no battle is shared: `supported().parity2` is false, and the lobby offers Wander rooms
   only. Its branch has neither `SharedBattle.cs` nor `ModHost.Api61.cs`, so after both merges somebody has to say
   `parity2 = true` and add ParityV2 to `KnownRules` and `ArmRules`.
3. **mp-plugin-host.** A host change ends the shared battle for everybody today. `handover.game` still needs
   `battle_capable`, `fiend_capable` and `in_battle` from the battle.
4. **mp-plugin-chat, -marks, -host.** `git merge-tree` finds no conflict with any of the three. The merged code was not run,
   and each lane adds its own work to a frame: run the flood tests again after each merge.

## Not verified

- A battle between two real games, or anything over a real relay.
- The battle's window in a running game: its text is tested, its look is not.
- Play with the desktop mod. Such players are named, and no battle is shared with them.

## Choices to know about

- Everybody in the room must run FFXU with the same battle data, those who only watch too; else nothing is shared, and the
  room is told whose game it is.
- A member who sends far more on the battle channel than any game does is no longer heard there, and the host plays for them.
- When the turn's time runs out, the others hear of it a tenth of a second later: only then is it known that the player did
  not choose in the same moment.
