# mp-plugin-integrate: the thirteen parts of the multiplayer mod in one

All Stage 2 lanes and `mp-pair` are merged into the bundled mod `mods/multiplayer`, on Stage 1 (`ffxu-dev` 573bb1062, Mod API 69).
It is **off by default**, and a fresh profile opens no socket.

## What works, and what waits for FFXU

| Part | State on API 69 | Seen in real players |
| --- | --- | --- |
| Lobby, presence | works | yes |
| Co-op, Fiend Master | works between FFXU players | yes, two players and one battle each |
| Overdrives shared in those battles | passes its tests | no |
| Chat (off until the player turns it on), marks, follow, host handover | passes its tests | no |
| Visible fiends; claimed (caps2 0x20) only where a touch can begin a battle | passes its tests | no |
| Others' scenes, walking as a person of the room | passes its tests | no |
| Rally (latecomers) | the guest's side only, behind `supported().rally`, which no FFXU has | cannot be |
| Duels, blitzball duels | protocol only; claims 0x40/0x80 and 0x01/0x02 stay 0 without the game's side | cannot be |
| Hunt | the rules only; such a room is not joined | cannot be |

## How it is put together

- **`main.lua`**: the core. One frame handler takes messages, reads them, and runs battles, presence, marks, follow and drawing.
- **`lib/extras.lua`** (new): the other four frame handlers, each with a budget of its own: visible fiends and Hunt; blitzball
  duels; duels; scenes and Possess. It is also the only place where capabilities are claimed (`extras:claims()`).
- **`lib/quiet.lua`** (new): the one owner of `ffxu.encounters.set`. Random battles stay away while follow or the fiends want it.
- **`ffxu.battle_sync` has one holder at a time.** `lib/battle.lua` holds it in rooms of shared battles. In a Wander room it is
  lent to the fiends, armed as `"guest"`. `hold()` hands it over when a room's mode changes.
- **`room:route`**: a channel whose messages go to its part unread. Each part says how long its messages may be, so none is dropped
  for its length, and none raises another's limit.

## Checks

| Check | Result |
| --- | --- |
| `python3 -I tools/check-privacy.py` | exit 0 |
| `tools/unity.sh check` | exit 0, at b193b842e |
| `python3 -I tools/check-test-filter.py --base ffxu-dev "Multiplayer\|..."` | exit 0, all 17 changed test classes are selected |
| `tools/tests/net_relay_tests.sh`, all `Multiplayer*` classes and the guards, at 383a5f3cc | 3130 total, 3128 passed, **2 failed**, 0 inconclusive, 0 skipped |
| the Co-op class again, the same way | 594 total, **594 passed**, 0 failed, 0 inconclusive, 0 skipped (at 873c4bd27; 563 of them Co-op) |
| `tools/unity.sh build linux64` | exit 0 |
| `tools/tests/mp_pair_tests.sh` | 100 checks passed |

**The two failures** were `AfterAStallTheBattleCatchesUp(2000,True)` and `(8900,False)`, both at 19:41:18, both with "Disk full"
while the test wrote its copy of the mod to `/tmp`. The disk had room again when it was looked at, at 20:58; what filled it is not
known. Both passed in the repeat, which kept its temporary files on another disk. So **every case has passed at the final code, but no
single run of everything was free of failures**. After 383a5f3cc came a figure in the mod's README, one test (`NetworkModsAreOffInAFreshProfile`; its class passed in Unity again,
without the relay) and this report.

| Class | Cases | Most steps in a call |
| --- | --- | --- |
| Chat | 169 | 17,858 |
| Marks | 88 | 17,850 |
| Coop | 563 | 17,839 |
| FiendMaster | 367 | 17,825 |
| Extras | 77 | 17,557 (the core; its own handlers 14,962) |
| Presence | 77 | 17,543 |
| Mod | 146 | 17,150 |
| BattleWiring | 113 | 17,108 |
| Handover | 43 | 16,923 |
| Blitz | 390 | 16,702 |
| Overdrive | 126 | 13,379 |
| Integration | 7 | 12,761 (loading the mod) |
| Fiends | 179 | 11,129 |
| Duels | 293 | 9,530 |
| Follow | 73 | 7,151 |
| Scene | 254 | 5,564 |
| Rally | 133 | 4,695 |

These are the figures that the tests print (`steps.py`); a test that prints none can have seen more, up to the limit that it checks.

### Steps of each frame handler

The free budget is 20,000 steps a call; the tests allow 18,000.

| Handler | Most steps |
| --- | --- |
| core | 17,858 |
| visible fiends and Hunt | 11,129 |
| blitzball duels | 16,702 |
| duels | 10,279 |
| scenes and Possess | 14,962 |

**The core's margin is small**: within 150 steps of the tests' limit in the worst flood, and some 2,100 under the free budget. Its
work is filled up to a fixed limit, so whatever is added to that handler needs a price of its own there.

### Live runs, on a relay on loopback

The player was built from 383a5f3cc and ran hidden on x-left, through `tools/mp-pair.sh`. The relay was `ffx-multiplayer-server` on
127.0.0.1. The public relay was never contacted.

| Run | Result |
| --- | --- |
| `--bot` (M1) | PASS: the bot's figure walks beside the player with its name tag, seen in the picture |
| `--two` (M1) | PASS: each game has the other in its room and shows its figure |
| `--coop` (M2) | PASS: one shared battle, won after 13 turns, 13 of 13 hashes equal in both games |
| `--fiends` (M3) | PASS: the same with the second player's fiends, 13 of 13 hashes equal |

Not tried live, only in EditMode: more than two players, a defeat with this version (an earlier one was: 27 of 27 hashes equal), a
player's Overdrive in a shared battle, visible fiends, others' scenes, walking as somebody else, chat, marks, the way to the host's
room, a change of host.
In the shared battles nobody chose by hand: Confirm was pressed every 2 s, and the rest was instinct.

## For the reviewer

**Rules of reviewed lanes that changed here**

1. `lib/overdrive.lua`: the host's score for somebody else's character no longer counts. With Take Turns the scores are kept per
   player. The tests that pinned the old rule were rewritten.
2. Co-op's D1 is stricter: a long odd battle message counts as 8. Messages over 8 KiB are not looked at between Go and End.
3. The Start of a shared battle goes out one step after the battle began (`battle:send_start`), once FFXU has said that the
   Overdrives are shared.
4. N5 is fixed: a message that was put off is read before more are taken.
5. A guest in a running battle declines the host's role ("not in this battle"), since nobody can take a battle over.
6. The lobby's list of rooms is 156 units high instead of 220 where rooms of shared battles can be made. With the row for the kind
   of room the window did not fit whole at 1280x720.

**Tests that changed**

- `FakeRelay.cs` has `ModFrames.Fire`, which runs each frame handler by itself and holds each under 18,000.
- Handover uses `held_battle` in place of `battle`, and leaves the "Battles are not shared:" toasts out. Coop leaves out the toast
  "Multiplayer keys:".
- Marks: "another mode" is Hunt now, since Co-op rooms are played. It also expects the key `walk_as=Y`.
- Mod: the heading is "Create a room".
- Fiends: `caps2()` is 32, not 0.
- New: `MultiplayerIntegrationTests`, `MultiplayerExtrasTests`, `MultiplayerBattleWiringTests`.

**Known mistakes in the history**

- The tests of dd3bf7cca and ed15780ee do not compile in Unity (a name clash in one test file, mended in 383a5f3cc), so a bisect has
  to skip those two.
- The message of the commit that merged Co-op and Fiend Master says that all prices of `main.lua` were measured again. Only those
  that the merge touched were, at that point; the rest followed with the join.

## Open

1. **Smarter Autobattle is on by default and keeps battles from being shared.** FFXU shares none while a mod plays the auto-battle. A
   Co-op room then says so by name, and visible fiends are not claimed. The owner has to decide whether that mod should step aside in
   a room of shared battles. The live runs switch it off in a copy.
2. **A lost battle ends for the others only once the player leaves the Game Over screen.**
3. Rally, both kinds of duels and Hunt need work in FFXU before they can be played.
4. **For M4 (`mp-mixed-check`)**: nothing here was tried against the desktop mod live. Its published vectors and one of its
   recordings were read, as listed above.

## Left in `.scratch/mp-plugin-integrate/`

- `full.sh`, `sum.py`, `steps.py`: the full run with the relay, all vectors and the fiends' recording, its results by class, and the
  most steps by class. (The step figures of `sum.py` are too low for Coop, FiendMaster and BattleWiring: it reads one form only.)
- `q.sh`, `q2.sh`, `harness/`: the quick runner outside Unity, and the programs that measured the prices.
- `full5.*` (everything), `full6.*` (Co-op again), `full4.*` (the merge of Co-op and Fiend Master), `full2.*` (the core alone),
  `final-*.txt` (check, build, live).
- The pictures and logs of the live runs are in `.scratch/mp-pair/runs/`.
