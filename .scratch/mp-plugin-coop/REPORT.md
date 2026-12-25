ready 7b3dc6a99d8f8f582af8908b8fcb43747ed60d31

# mp-plugin-coop: the Co-op Party core of the multiplayer mod (stage 2, M2)

**The newest part is "After Review 4 (Fix Round 4)" at the end. Its figures replace the ones before it.**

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

## After Review 1

Majors A1 to A5 and minors B1 to B5 are fixed. B6 (`README.md`) waits until ParityV2 is switched on. Where this section and the
text above differ, this one counts: the figures above are those of `46cf732b6`. `mod.toml` is unchanged (`api = 60`,
`enabled = false`), and nothing in `Runtime/`, `native/`, `Settings/`, `Packages/` or `lib/chat*.lua` was touched.

### Commits

| Commit | Finding | What changed |
| --- | --- | --- |
| `a7de3e877` | B2 | up to 4 announces a member and stay are let through, in every mode |
| `04c021be4` | A4 | hashes are compared per player, so made-up ones do not use up the warning of a real split |
| `fc239ab4d` | B3 | a guest whose battle ends without the others says so (Dropped 4) |
| `daaf164e6` | found here | the menu of a seat that moved opens only when nothing was chosen for it before |
| `a1a21c7a6` | A1 | the room's settings are parsed in the battle's own part of a frame, at a price |
| `ff2fb69c2` | A2, A3 | the next battle's row keeps 8 messages of the host and 2 of another, read one by one; commands count up to 64 turns ahead of the host's last hash, 16 for each player and turn |
| `4272c742a` | A4, A5, B1, B4 | floods are counted by the relay's clock, the same in every game; the host is never muted; long bodies are looked at once |
| `04ae5c66f` | A4 | the player is told whole why a battle was let go |
| `1b59a606b` | found here | our menu shuts in time while a pile of messages waits (Take Turns) |
| `81bb22215` | B4 | the prices of what the link brings, as measured |

The last two mend what this round itself had made worse up to `04ae5c66f`. Two prices that were too high had been lowered, and
they had covered others that were too low: 8 cases in **Wander** rooms went over 18,000 steps (18,760 at most). And taking turns,
an honest player could drop out while the messages of a late link came in.

### Red, then green

The final `MultiplayerCoopTests` (379 cases) on the mod as reviewed: 311 pass, **68 fail**. On `81bb22215`: 379 pass.

| Finding | Test | Red of cases |
| --- | --- | --- |
| A1 | `SettingsOf4KiBAreReadAtTheirPriceWhenABattleBegins` | 6 of 6 |
| A2 | `WhatComesForTheNextBattleCostsNoFrameMoreThanItMay` | 2 of 4 |
| A3 | `CommandsForFarTurnsTakeNobodysPlace` | 12 of 24 |
| A4 | `ALateLinkJudgesAFloodAsTheOthersDid` | 3 of 9 |
| A4 | `AFloodOfCommandsIsCutAtTheSamePlaceInEveryGame` | 2 of 18 |
| A4 | `WhoStoodStillNeverShutsTheHostOut` | 2 of 4 |
| A4 | `AHostWhoFloods...`, `WhoWasTooLoud...`, `MadeUpHashes...` | 1 of 1 each |
| A5 | `SettingsAtTheRelaysLimitsDoNotFillTheInboxInACoopRoom` | 9 of 24 |
| B1 | `AWatchersLargeBodiesKeepNoStartFromTheGuests` | 8 of 8 |
| B2 | `ASecondAnnounceThatComesWithTheChangeToCoopCounts` | 1 of 2 |
| B3 | `AGuestWhoseBattleEndsFirstKeepsNobodyWaiting` | 4 of 4 |
| B4 | `AFloodInACoopRoomWithoutABattleStaysInItsBudget` | 4 of 40 |
| found here | `TheMenuOfASeatThatMovedOpensOnlyWhenNothingWasChosenForIt` | 1 of 1 |
| found here | `OurMenuShutsWhenWeHaveChosenHoweverManyMessagesWait` | 11 of 22 |

- That last test was written against a fault of this round: on `04ae5c66f` 5 of its 22 cases failed ("a turn was played here that
  was not yours"). The 11 red on the reviewed mod are the other pile, of battle messages: there the battle never ended.
- `AGuestManyTurnsBehindMissesNoCommand` (2 cases) passed on the reviewed mod as well: it guards, it proves no fix.

### Worst frames

In Unity, on `81bb22215`. The tests allow 18,000 steps; a call is never stopped under 20,000.

| Load | Steps |
| --- | --- |
| a flood with poses, Wander room | 17,944 |
| settings flood, Co-op room of 16, 10 fps, in a battle | 17,879 |
| a room that goes through a door together | 17,829 |
| the lobby's own floods | 17,783 |
| floods on the battle channel, in a battle | 17,336 |
| floods in a Co-op room without a battle | 17,192 |
| after a stall | 17,131 |
| large bodies from a watcher | 17,004 |
| settings of 4 KiB when a battle begins | 16,441 |
| the row behind the next battle | 12,704 |

**The margin is 56 steps at worst.** Whatever is added to the frame handler needs its own price there.

### Checks, all on `81bb22215`

| Check | Result |
| --- | --- |
| `python3 -I tools/check-privacy.py` | exit 0, clean |
| `python3 -I tools/check-test-filter.py --repo ... "<filter>"` | exit 0, all 3 test classes selected |
| `tools/unity.sh check` | exit 0, `FFXU compile ok` |
| `tools/tests/net_relay_tests.sh "<filter>"` | exit 0: 633 total, 633 passed, 0 failed, 0 skipped |
| of these | Coop 379, Mod 146, Presence 77, the guards 31; `TestRelayBringsTwoLobbiesTogether` tcp and ws passed |
| Coop tests over B611's built API, outside Unity | 377 passed, 0 failed, 2 skipped |
| the reviewer's probes, outside Unity | 572 passed, 0 failed, his 400 random battles among them |

- The relay ran on 127.0.0.1 only. The filter is the one under "Tests" above.
- The probes for settings floods, idle floods and a real battle's pace were left out: the new tests cover the first two, and the
  third was not run again.
- In 1 of the 400 random battles (seed 276, two players) the guest dropped out: "Yuna does not answer: the host plays for them."
  That is the rule for a silent player, and the mod as reviewed ends that battle the same way. Nothing split.

### Changed in tests that were there

- The fake relay writes its clock into each message, as the real one does. The floods' messages come from one helper.
- `AfterAStallTheBattleCatchesUp` has two more lengths of a stall.
- My own settings flood first asked for 20 turns in 55 s and now asks for 12. The worst flood (4 KiB, never the same, 16 members,
  10 fps) lets the made-up game play a turn only every three or four seconds. **While a host floods like that, battles are slow.**

### Still open

- No battle between two real games has been played, and none over the real relay: those tests cover the lobby only.
- A guest over 64 turns behind the host leaves the shared battle and plays on alone. That is new, and by design.
- `git merge-tree` now finds conflicts with `lane/mp-plugin-chat` (`main.lua`) and `lane/mp-plugin-marks` (`main.lua`,
  `lib/room.lua`); `lane/mp-plugin-host`, `lane/mp-battle-api` and `ffxu-dev` are clean. "No conflict with any of the three"
  above no longer holds. Run the flood tests again after each merge.

### Left in `.scratch/mp-plugin-coop/`

`fix1/` has the logs behind these figures (`relay2.log`, `check3.log`, `all4.txt`, `red-all.txt`, `menu-red.txt`, `real4.txt`,
`probes2.txt`) and the scripts that made them. `harness/` is the runner outside Unity; its `UnityEngine.CoreModule.dll` is a stub
of mine. `review-r1/` keeps the review's probes and logs; its `overlay/` is removed.

## After Review 2 (Fix Round 2)

C1, C2, A5, C4 and C5 are fixed, in one commit, `a1858c0de`: C1, C2 and A5 are all in the loop that takes messages from the link.
C6 was not part of this round and is still open. `mod.toml` is unchanged (`api = 60`, `enabled = false`). Only `main.lua`,
`lib/battle.lua`, `lib/room.lua` and `MultiplayerCoopTests.cs` changed, and no test that was there before was edited.

### What changed

| Finding | Cause | Now |
| --- | --- | --- |
| C1 | every word on who hosts asked anew who is heard, twice, and neither was counted | it is asked when the first such word comes and when the last is read, and each word is counted |
| C2 | a Start under 8 KiB was looked at several times; a look costs a step for every 16 bytes | a Start of any size is set aside after two looks, both counted; what waits is not looked at again |
| A5 | a frame at 10 fps took slightly less than came in: its share was used up in 98 of 100 frames, with messages left over | only the newest settings wait, the older ones are never parsed; poses and settings cost less each |
| C5 | the battle channel was heard only once the change to Co-op had been read | it is heard from the moment the change comes in, and closed again if the change is taken back |
| C4 | the comments said that every game leaves out the same messages | they say it for messages to everybody, and what differs for those to one player |

- **A small change in what is counted:** a long message on the battle channel that is no Start is dropped, but no longer counts
  towards its sender's flood limit. For those over 8 KiB that was so before. (Review 3's D1: undone in fix round 3.)
- The first version of the C5 fix stopped the mod when settings came after a room was left. A test that was there found it.
  It is fixed, and `WhatStillComesOfARoomThatIsLeftIsNotHeard` covers it.

### Red, then green

147 new cases. On the mod as reviewed (`298439729`) **95 fail**, 30 of them because the mod was stopped. On `a1858c0de` all pass.

| Finding | Test | Red of cases | Worst frame before | Now |
| --- | --- | --- | --- | --- |
| C1 | `ABurstOfWordsOnWhoHostsStaysInItsBudget` (20 to 128 words, Wander, Co-op, in a battle) | 29 of 48 | 16 stopped | 15,460 |
| C1 | `WhoStoodStillReadsTheWordsOnWhoHostsInItsBudget` (0.3 to 3 s, Wander and Co-op) | 32 of 32 | 12 stopped | 15,244 |
| C2 | `StartsOfAnySizeCostWhatIsCountedForThem` (1 and 5 Starts of 4,000 and 8,160 bytes) | 16 of 32 | 23,866, 2 stopped | 16,731 |
| C2 | `AFloodWithStartsOf8000BytesInItStaysInItsBudget` | 7 of 20 | 19,245 | 16,751 |
| A5 | `MinutesOfSettingsAtTheRelaysLimitsCloseNoLink` | 5 of 5 | 17,348 | 16,505 |
| C5 | `AStartThatComesWithTheChangeToCoopIsPlayed` | 6 of 6 | the others waited 12 s | under 5 s |
| C5 | `AChangeToCoopThatIsTakenBackHearsNoStart` | 0 of 2: a guard | | |
| C5 | `WhatStillComesOfARoomThatIsLeftIsNotHeard` | 0 of 2: a guard | | |

### A5: 420 s of settings, 16 members, 10 fps, in a battle

| Settings | Before | Now: most waiting in the first 30 s | Now: most waiting after that | Turns played |
| --- | --- | --- | --- | --- |
| 3,300 bytes | open, 1,935 waiting and growing | 675 | 90 | 220 |
| 3,440 bytes | closed after 120 s | 700 | 90 | 203 |
| 3,485 bytes | closed after 95 s | 687 | 90 | 189 |
| 3,700 bytes | closed after 169 s | 656 | 91 | 207 |
| 4,080 bytes | open, 1,219 waiting and growing | 587 | 78 | 218 |

The first seconds bring more because the relay lets a member send 600 messages at once. The test allows 200 waiting after 30 s.

### Checks

| Check | Result |
| --- | --- |
| `python3 -I tools/check-privacy.py` | exit 0, clean |
| `check-test-filter.py --base 8367fbdb4`, with "Multiplayer" and with the full filter | exit 0, `MultiplayerCoopTests` selected |
| `tools/unity.sh check` | exit 0, `FFXU compile ok` |
| `tools/tests/net_relay_tests.sh "<full filter>"` | exit 0: **780 total, 780 passed, 0 failed, 0 skipped** |
| of these | Coop 526, Mod 146, Presence 77, the guards 31; the relay tests (tcp, ws) passed |
| the reviewer's own probes of review 2, outside Unity | 998 cases, no mod stopped, worst frame 16,808 |

- These ran on `dc7b45eeb`. I then shortened that commit's subject, which made it `a1858c0de`; the files are the same (one tree).
- **The worst frame of the whole Unity run is 16,959 steps, so 1,041 are left to the tests' limit of 18,000.** It was 56.
- Over B611's built API (`3893ee6bc`, outside Unity, without the oldest flood tests and the 420 s one): 374 passed, 22 failed, 1
  skipped. None of the 22 points to the mod:
  - 20 are the new flood with Starts. That game's Starts were 27,253 bytes, and the test counted those of 8,000. With the count
    corrected in my copy all 20 pass (worst 16,742).
  - 2 come from my adapter, which was made before B611 knew ParityV2. Both tests fail there on the reviewed mod as well.

### Still open

- **Words on who hosts still close links.** At 400 a second, about what the real relay lets through, links close after 8 to 13 s
  at 10 and 30 fps, in Wander rooms too. No mod is stopped. At 60 fps the links held for the 15 s of the probe, with up to 1,272
  words waiting. The review's logs show the same for the older code. It was not in the findings, so I left it.
- **C6.** Four or five players just under the flood limit still close a link at 10 fps, after 43 to 52 s (38 to 44 s before). With
  three it held for the 90 s of the probe, but 2,218 to 2,780 messages were waiting by then.
- **C4 is a comment only.** Who sends different commands to two players can still split their games. With a hostile host 2 of 150
  random battles split (seeds 11 and 62).
- Frame rates under 10 fps were not tested.
- No battle between two real games has been played, and none over the real relay.

### For the merges

- `git merge-tree`: no conflict with `ffxu-dev`, `lane/mp-plugin-host` and `lane/mp-battle-api`. Conflicts with `lane/mp-plugin-chat`
  (`main.lua`), `lane/mp-plugin-marks` (`main.lua`, `lib/room.lua`) and `lane/mp-plugin-fiendmaster` (`main.lua`, and `battle`,
  `lobby`, `room` and `seats` in `lib/`). The merged code was not run.
- `room.waiting` is gone: what waits on an opened channel is in `room.opened[channel].from[player id]`. `battle:set_aside` takes the
  sender's id. The prices in `main.lua` were measured anew: measure again after each merge, do not pick them from one side.
- "What waits for other lanes", item 2, is partly done: `lane/mp-battle-api` now says `parity2 = true` and knows ParityV2's rule.

The logs and scripts behind these figures are in `.scratch/mp-plugin-coop/fix2/`, only in this worktree.

## After Review 3 (Fix Round 3)

D1 and D2 are fixed, in one commit, `28b00486d`. Only `main.lua`, `lib/battle.lua` and `MultiplayerCoopTests.cs` changed; no line of
an existing test was touched. `mod.toml` is unchanged (`api = 60`, `enabled = false`).

| Finding | Cause | Now |
| --- | --- | --- |
| D1 | a long battle message that is no Start was dropped before it was counted, so its sender was never muted | it counts as one message, like any other, without a third look at it. A player who floods loses their seats; a host who floods ends the sharing, and the guests are told why |
| D2 | long settings took the place of those that wait only while their mode was the same | they do whatever their mode is, and the newest mode counts. `lib/battle.lua` is told only of a change to Co-op it does not know of yet |

Telling `lib/battle.lua` of every change of mode, as the first version did, brought a frame to 18,020 steps.

### Tests

27 new cases, 85 s in Unity. The first two tests failed in every case on the mod as reviewed (`a1b352583`).

| Finding | Test | Red of cases | Worst frame now |
| --- | --- | --- | --- |
| D1 | `LongMessagesThatAreNoStartCountForTheirSender` (player and host; 1,500 and 3,440 bytes; 3 members at 10 and 15 fps, 16 at 15 fps; 60 s) | 12 of 12 | 16,501 |
| D2 | `SettingsWhoseModeChangesEachTimeCloseNoLink` (3,300, 3,440 and 3,600 bytes, 16 members, 10 fps, 150 s) | 3 of 3 | 16,587 |
| D2, C5 | `LongSettingsThatOverwriteEachOtherLoseNoChangeOfMode` (six orders of Co-op and Wander, with a Start behind them) | 0 of 12: a guard | |

In the D2 test at most 87 messages wait after the first 30 s. Before, it was 1,259 and 1,839, and at 3,440 bytes the link closed
after 83 s.

### Checks, all on `28b00486d`

| Check | Result |
| --- | --- |
| `python3 -I tools/check-privacy.py` | exit 0, clean |
| `check-test-filter.py --base 8367fbdb4`, with "Multiplayer" and with the full filter | exit 0, `MultiplayerCoopTests` selected |
| `tools/unity.sh check` | exit 0, `FFXU compile ok` |
| `tools/tests/net_relay_tests.sh "<full filter>"` | exit 0: **807 total, 807 passed, 0 failed, 0 skipped** |
| of these | Coop 553, Mod 146, Presence 77, the guards 31; the relay tests (tcp, ws) passed |
| Worst frame of that run | **16,968 steps** (a lobby flood in `MultiplayerModTests`); 16,820 in the Coop tests |
| 254 of review 3's own probes, outside Unity | no mod stopped, worst frame 16,744; 8 links closed, see below |

In review 3's settings probes (3,000 to 4,080 bytes, another mode each time or every second time) every link stays open for the whole
420 s, with at most 66 messages waiting at the times they look.

### Still open

- **3,440 bytes at 10 fps in a full room of 16 still close links**, after 15 to 23 s, also when the messages are on the battle
  channel. Review 3 saw the same with its own fix for D1, and on channels nobody reads. It left to the lead whether that needs a ticket.
- Not run again: review 3's random mixes, the tests over B611's API, and `git merge-tree` with the other lanes. `main.lua` has a new
  price (`EXPECTING`): measure again after each merge.
- What fix round 2 lists as open still is: words on who hosts, C6, commands to one player only, no battle between two real games.

The logs and scripts are in `.scratch/mp-plugin-coop/fix3/`, only in this worktree.

## After Review 4 (Fix Round 4)

E1 is fixed, in one commit, `7b3dc6a99`: one line of `lib/battle.lua` and one new test. No existing test was touched. `mod.toml` is
unchanged (`api = 60`, `enabled = false`).

| Finding | Cause | Now |
| --- | --- | --- |
| E1 | while a word on who hosts waits to be read, everybody is heard, and so was a sender who is muted. Their long messages got the second look again and filled the frame, so the word was hardly ever read | `battle:hears` says no for a muted sender first. The word is read, and the shared battle ends for everybody |

The line is the one review 4 tried. `self.deaf` is always a table: `reset()` makes it, and `new()` calls `reset()`.

### Test

`AWordOnWhoHostsLetsNobodyBackInWhoFloods`: 3,440 bytes that are no Start, at the relay's limits, 3 members, 60 s, with one
`HostChanged` after 1 s. The first link closed, without the fix:

| Who floods | 10 fps | 12 fps | 15 fps | With the fix |
| --- | --- | --- | --- | --- |
| player | 7 s | 11 s | 29 s | open; worst frame 16,332 |
| host | 8 s | 11 s | 37 s | open; worst frame 16,465 |

All 6 cases failed before the fix and pass with it. In the second half of the minute no message waits. The times are from the
quick runner outside Unity; the test was not run in Unity without the fix. The steps are the same in both.

### Checks, all on `7b3dc6a99`

| Check | Result |
| --- | --- |
| `python3 -I tools/check-privacy.py` | exit 0, clean |
| `check-test-filter.py --base 8367fbdb4`, with "Multiplayer" and with the full filter | exit 0, `MultiplayerCoopTests` selected |
| `tools/unity.sh check` | exit 0, `FFXU compile ok` |
| `tools/tests/net_relay_tests.sh "<full filter>"` | exit 0: **813 total, 813 passed, 0 failed, 0 skipped** |
| of these | Coop 559 (6 new), Mod 146, Presence 77, the guards 31; the relay tests (tcp, ws) passed |
| Worst frame of that run | **16,968 steps** (a lobby flood in `MultiplayerModTests`), as before; 16,820 in the Coop tests, 16,465 in the new one |

### Still open

- **8 members at 10 fps still lose links** when the relay says `HostPending` and `HostSettled` during the flood: after 105 s (player) and
  111 s (host). Review 4 saw the same with this fix, and such a room closes after 95 to 118 s without any word too. I ran 22 cases of its
  hand-over and stall probes again, outside Unity (3,440 bytes; 3, 4 and 8 members; 10 to 15 fps): the other 20 stay open.
- From review 4, not run again: a host who mixes mode changes into the flood closes links after 44 s (Wander room of 8, 10 fps), and a
  pair of words on who hosts in every frame still closes them at 10 fps.
- What fix rounds 2 and 3 list as open still is.

The logs and scripts are in `.scratch/mp-plugin-coop/fix4/`, only in this worktree.
