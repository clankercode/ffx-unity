land

# mp-plugin-integrate, review 1

Reviewed: `659747af2` (`659747af20ed247e4f030dc0dd702b993919a4be`) against `ffxu-dev` `e11a9ce55` (merge base `573bb1062`).
Reviewer model: claude-opus-5-6. No tracked file was changed and nothing was committed.

**0 blockers, 0 majors, 5 minors. All five can be fixed after landing.**

`MOD` = `unity/FFXUnity/Assets/StreamingAssets/mods/multiplayer`, `T` = `unity/FFXUnity/Assets/FFXU/Tests/EditMode`.
"Quick harness" means the tests' own sources, compiled and run on Mono outside Unity against the built `FFXU.Modding.dll`.
Its figures are not Unity figures.

## Findings

### Minor 1: a new test depends on how busy the machine is

`T/MultiplayerExtrasTests.cs:943-960`, `NothingCostsMoreThanItIsCountedFor`.

- **What happens.** It failed in my first full pass: "took too long and was stopped (key: over its 4 ms budget)", at line 960.
- **Why.** Line 960 moves 48 people in one key call. That takes 21,226 steps (quick harness), more than the 20,000 free ones, so
  the 4 ms wall clock decides. A busy machine then fails it.
- **Not a fault of the mod.** In play the same work stops at `SCENES` = 17,000 steps (`MOD/lib/extras.lua:14`, `:510`).
- **Fix.** Move fewer people per call (24 is enough for a price per person), or raise `ModHost.EventBudgetMs` in this test.

### Minor 2: more than four Overdrive results of one player in one frame are thrown away, and the battle can part

`MOD/lib/overdrive.lua:163` (`LOOKS` = 4), `:531-537`; `MOD/lib/battle.lua:1211-1212`.

- **What happens.** After a long silence of one link, all that waited arrives in one frame. `battle:tick` hands every score to
  `od:on_wire` at once, which refuses the fifth and later ones of a player. That turn then counts as a miss in one game only, and
  the battle ends in DESYNC.
- **Seen (quick harness).** 2 of 60 random runs (seeds 17 and 53). In a controlled run a link 30 s late, at one result every 6 s,
  and one 55 s late, at one every 10 s, ended in DESYNC. 9 s and 20 s late stayed in step. When the others have to wait for the
  silent player's own turns (96 cases) nothing was lost.
- **How likely.** It takes a relay link that hangs for about half a minute and then delivers. A game that stands still is let go
  after 10 s, before this can happen.
- **Where from.** `LOOKS` = 4 is in the reviewed Overdrive lane, whose review knew of the loss. It matters more here, because
  Co-op counts messages so that a late link judges like the others.
- **Fix.** Hand over at most four scores of a player per frame, and keep the rest for the next one.

### Minor 3: two claims in the README do not hold with everything switched on

`MOD/README.md:191-200`.

- **"One member sending all the relay allows does not fill the link's inbox at 10 frames a second or more."** With chat, marks,
  handover, a room of 16 and a shared battle of Overdrives together (quick harness), one such sender at 10 fps kept the battle
  from beginning within 37 s, and the link closed with "inbox full" after 42 s. At 12 fps the battle began after 33 s. At 15 fps
  and more it was fine. The README names one exception (a room of 16 while this player sends long `/dm`s), but not this one.
- **"The core 17,900 [steps]."** The same mix reached **18,724** in 1,008 random runs, and 18,639 in a search of 683 more. That is
  over the tests' limit of 18,000 and still under the free 20,000. No mod was stopped. The real margin seen is about 1,280 steps.
- **Fix.** Say 15 fps and 18,800, or name the conditions. Add one test with all of it on at once.

### Minor 4: `mp-pair.sh` can lose its last lines on a TERM, and its test fails now and then

`tools/mp-pair.sh:36`, `:591-592`, `:608`; `tools/tests/mp_pair_tests.sh:294`.

- **What happens.** `mp_pair_tests.sh` failed in 2 of my 7 runs ("a deaf player gave 143"). When the TERM lands while
  `verdict ... > "$dir/verdict.txt"` runs, the EXIT trap still has that redirection. Its notes, "did not quit when asked" among
  them, go into `verdict.txt` instead of the terminal.
- **What stays right.** The exit code, the clean-up and `steps.log`.
- **Where from.** The same line is in the merged mp-pair head `32d8f9c3b` (its line 533), so this is older than the integration.
- **Fix.** Let `note` write to a copy of the terminal's descriptor (`exec 3>&1` at the start, `>&3` in `note`).

### Minor 5: the lobby still scrolls at 1280x720 when Co-op or Fiend Master is picked

`MOD/lib/lobby.lua:227` (`max_height` 156), `:354` (window 800); `T/MultiplayerModTests.cs:984-990`.

- **What happens.** Those two modes add a line of text and a row for the turns. The shorter list makes up for the row of modes
  only, so the window grows past its 800 and gets a scrollbar. Everything can still be reached by scrolling.
- **Measured in Unity,** with a test of mine like `ANoticeIsSeenAndMovesNothing`, in a scratch copy of the project. It gives the
  lane's own figures for Wander. The table shows how far the content is over what fits:

| Rooms listed | Wander | Co-op | Fiend Master |
| --- | --- | --- | --- |
| 0 | fits | fits | fits |
| 2 | fits | 11 | 29 |
| 64 | fits | 49 | 67 |
| 90 | 14 | 68 | 86 |

- **Why no test saw it.** The lane's layout test has Wander picked and at most 64 rooms.
- **Fix.** Make the list shorter still while one of those modes is picked, and add the modes to that test.

## The six changed rules

| # | Rule | Verdict | What I checked |
| --- | --- | --- | --- |
| 1 | Whose Overdrive score counts | correct | Only the player who commands the character counts, so the host cannot score for somebody else's. With Take Turns results are kept per player. See minor 2 for late links. |
| 2 | Co-op's D1 is stricter | correct | A long odd message counts 8, Wakka's Reel 1. Messages over 8 KiB are not looked at between Go and End. E1 is identical to the reviewed lane. D2 is kept and now covers every kind of shared battle. |
| 3 | The Start goes out one step later | correct | Without Overdrives it goes out in the same tick. A battle that ends before its Start says nothing to the room. Overdrives are let go on every early end: a test covers 10 ways, each twice. |
| 4 | N5: a message put off is read first | correct | The standstill is gone: after a flood stops, the queue drains and the battle goes on. Moderate floods (50 to 200 messages/s) never dropped the link at 10, 15 or 30 fps. See minor 3 for the limit. |
| 5 | A guest in a battle declines the host's role | correct | `in_battle` (`main.lua:318`) names only a battle this player hosts, so a guest answers "not in this battle". Tested. |
| 6 | The list of rooms is 156 high | works for Wander only | With Wander picked the window fits whole at up to 64 rooms (736 of 736, no scrollbar). With Co-op or Fiend Master picked it scrolls: minor 5. |

## How the parts work together

| Point | Result |
| --- | --- |
| `room:route` | Each channel keeps its own length limit. No part raises another's, and limits are worked out again when parts change. |
| `extras:claims()` | Honest. Rally, duels, blitzball duels and Hunt claim nothing without the game's side. 0x20 (visible fiends) is claimed only when a touch can begin a battle. |
| `lib/quiet.lua` | The only caller of `ffxu.encounters.set` in the mod. |
| `ffxu.battle_sync` | One holder at a time. `hold()` hands it over when the room's mode changes, and lending to the fiends in a Wander room gives it back. |
| `chosen()` (`battle.lua:645`) | Uses `pairs`, so a gap in the turns does not cut the list short. |
| Scenes and Possess | Actors are released slot by slot. Nothing in the mod calls `release_all_actors`. |
| Leaving a room | `extras:leaves()` holds the LeaveRoom back until scenes, fiends and duels have ended. |

## Off by default, and scope

- `mod.toml`: `enabled = false`, `api = 69`, `net = true`, `shared_battle = true`. `AllowNetworkMods` is false in a fresh profile, and
  a test holds that. So a fresh profile opens no socket.
- No public relay address is in the mod, its tests or `mp-pair.sh`. That tool refuses any relay that is not on 127.0.0.1.
- The merged tree leaves `native/`, `Runtime/` and `Editor/` exactly as they are in `ffxu-dev`.
- Beyond the brief's list the branch also tracks the other lanes' `.scratch/mp-*/REPORT.md`, `REVIEW.md` and `fix-1.txt`.
- All 15 merged heads are ancestors of HEAD, and every lane's last review has no blockers or majors. Except for Rally, each
  merged head has exactly the mod and tool code that was reviewed.
  - **Rally**: `c63743aec..600cd7c5e` changes 63 lines of `lib/rally.lua`, mostly comments. The code part (height no longer
    counts, somebody who is loading counts as far, latecomers in a fixed order) is right, and nothing in FFXU can reach it yet.
  - **mp-pair**: after the merge this lane added about 100 lines (`--coop`, `--fiends`). I read them and found nothing beyond
    minor 4.

## Checks

| Check | Result |
| --- | --- |
| `git status --short`, HEAD | empty at the start, after pass 1 and after pass 2; HEAD stayed `659747af2` |
| `python3 -I tools/check-privacy.py` | clean, exit 0 |
| `python3 -I tools/check-test-filter.py --base ffxu-dev "..."` | exit 0, all 17 classes selected |
| `git merge-tree --write-tree ffxu-dev HEAD` | exit 0, tree `eefeaebcc`; repeated after pass 2 |
| `tools/unity.sh check` (in a mirror) | `FFXU compile ok`, exit 0 |
| `tools/tests/mp_pair_tests.sh` | 5 of 7 runs passed with 100 checks; 2 failed (minor 4) |
| `tools/tests/net_relay_tests.sh`, pass 1 | 3131 total, 3130 passed, **1 failed** (minor 1), 0 inconclusive, 0 skipped |
| `tools/tests/net_relay_tests.sh`, pass 2 | exit 0: **3131 total, 3131 passed, 0 failed, 0 inconclusive, 0 skipped** |

Both passes ran all 17 classes and the guards in one go, at HEAD, with a real relay on 127.0.0.1, all vectors and the fiends'
recording. Results: `.scratch/unity-EditMode.SIbN1mEp.xml` (pass 1) and `.scratch/unity-EditMode.l1sqINjZ.xml` (pass 2).
During pass 1 I also ran heavy probes on the same machine. Pass 2 had none of mine beside it, but other sessions kept
the machine busy.

### Pass 2 by class

All passed. The step figures are the most that a test of the class printed.

| Class | Passed | Most steps |
| --- | --- | --- |
| Chat | 169 | 17,858 |
| Marks | 88 | 17,850 |
| Coop | 563 | 17,839 |
| FiendMaster | 367 | 17,825 |
| Extras | 77 | 17,557 |
| Presence | 77 | 17,543 |
| Mod | 147 | 17,150 |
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
| Guards | 32 | |
| **Total** | **3131** | |

## Most steps of each frame handler

The free budget is 20,000 steps a call; the tests allow 18,000.

| Handler | Unity tests (pass 2) | My mixed floods (quick harness) |
| --- | --- | --- |
| core | 17,858 | **18,724** |
| visible fiends and Hunt | 11,129 | 6,443 |
| blitzball duels | 16,702 | 16,434 |
| duels | 10,279 | 12,422 |
| scenes and Possess | 14,962 | 15,074 |

No handler reached 20,000 and no mod was stopped in either. Loading the mod takes 12,761 steps.

## Not verified

- **I ran nothing in a real player,** and used neither x-left nor the public relay. The lane reports that its live runs (`--bot`,
  `--two`, `--coop`, `--fiends`) passed at an earlier commit, 383a5f3cc. After it came a README figure, tests and the report.
- **Never seen live by anyone:** more than two players, Overdrives in a shared battle, visible fiends, others' scenes, Possess, chat,
  marks, follow, a change of host.
- The desktop mod was not run against this. Only its vectors and one recording were read (M4).
- The step, flood and late-link figures of the quick harness were not repeated in Unity. The probes were deleted with my scratch
  folder, as the brief asks.
- A 33,000-byte Start under a flood may never be read. An honest one is at most about 27,300 bytes, and up to 31,000 it always was.

## For the owner

**Smarter Autobattle is on by default and keeps battles from being shared.** With the default mods Co-op therefore does not work,
and visible fiends are not claimed. The mod says so in the room. This is a decision, not a fault of this lane.
