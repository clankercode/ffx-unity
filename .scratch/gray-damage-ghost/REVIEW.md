land with follow-ups at 8fab716a3 (B472 gray-damage-ghost after review; ffxu-dev b8b2d27ab merged)

# Review of lane B472 gray-damage-ghost (glm-5.4, high effort)

Worktree `/data/projects/ffx-unity-wt/gray-damage-ghost`, branch `lane/gray-damage-ghost`.
Reviewed `git diff ffxu-dev...HEAD` (19 files) against the brief and `REPORT.md`. The lane's tip is
66d91addf. On top of it: four merges of ffxu-dev (0cda2aafc at e2c79d173, 3571bb298 at 8791cb8cc, 39b9fe275 at
cfb459d24, 8fab716a3 at b8b2d27ab; ffxu-dev has moved on since the last) and four review commits:

| commit | what |
| --- | --- |
| 15964ec2c | a battle's start grace is counted in game updates, not reads (the one behaviour fix) |
| 4d9863fd8 | test: a real blow is drawn while the last battle's number is still listed; HUD comments |
| b6d4e924e | tests for the merge with B478: the next battle ends a word, a battle's end does not |
| f602178a4 | docs: the grace in game updates, what ends a float and a word |

The owner's picture is not reproduced. The lane closes every path I found by which something that is not
this battle's can be drawn as a number; the owner check below is the proof.

## What the lead must keep at land time (B478 and B472 meet in one method)

The merge with B478 (3571bb298) conflicted in one file, `Runtime/Modding/ModHudView.cs`, in
`HandleTransitions`. The merged method is exactly the union of the two lanes' versions:

```csharp
bool battleBegan = (battle && !_wasBattle) || battleStarted; // B478's left side, B472's right side
_wasBattle = battle;
if (map > 0) _lastMap = map;
if (battleBegan || mapChanged) ClearFloatWords();            // B478: never on leftBattle
if (!leftBattle && !mapChanged && !battleStarted) return;   // both sides as they were
ClearBattleFloats();                                         // B472: pooled floats, never the words
```

Keep, if ffxu-dev moves and it conflicts again:

1. `ClearFloatWords()` runs only on `battleBegan || mapChanged`. It must not run on `leftBattle`: a word
   plays on over the results (B478), and the next battle ends it, also when no frame out of battle reached
   the view (B472, the `battleStarted` operand).
2. `ClearBattleFloats()` runs on `leftBattle || mapChanged || battleStarted` and does not touch words. At
   the lane's tip it cleared "the detached ones, the words, and the channels"; the words had to leave it.
3. `Tick(..., bool battleStarted = false)` keeps the parameter, calls `HandleTransitions(battle, s.World.Map,
   battleStarted)` and then `PlaceWordsLayer(battle)`; the runtime passes its one-frame `battleStarted`.
4. `BattlerReplaced(int)` keeps the lane's channel clear, `_detached.ClearFollow` and `ClearBattlerWords`.
5. `ModHudView.FloatWords.cs` keeps B478 whole (`ConsumeFloatWords` on `_host.BattleTail`, `PlaceWordsLayer`,
   `_overResults`) plus the lane's one method, `ClearBattlerWords`. `ModHost` keeps B478's `BattleTail`
   (`BeginBattleTail` at battle end, `EndBattleTail` on BattleStart, RoomEnter and UnloadAll) untouched.
6. `Dispose` keeps `ClearFloatWords()`.
7. The tests of both lanes: B478's seven in `ModHudFloatWordTests` (five new, two renamed), the review's two
   there, `CaptureFloatTests`'s `FloatWordIsTakenFromBattleEndUntilTheNextBattleBegins` and
   `FloatWordsGraceEndsWhenEveryModIsUnloaded`, and the lane's
   `BossBarsApi14Tests.AFloatOfOneBattleNeverShowsInTheNextThoughNoFrameRanBetween`.

Each of the three ways to get that method wrong fails a test. Run at 39b9fe275, the method changed by hand for
the run and the whole filter (206 tests then) each time; the tree was put back after each (`git status`
clean). The method and every test named are the same at 8fab716a3 (B471 changed one other line of the file):

- a, B478's clear alone: the words go when a battle begins that the view saw begin, not on the `battleStarted`
  flag. 1 fails: the review's `ANewBattleEndsTheLastBattlesWordWithOrWithoutAFrameOutOfBattle`, the only guard
  of that operand.
- b, the lane's tip: the words go wherever the pooled floats go, at a battle's end too. 5 fail: B478's
  `AWordOutlivesItsBattleAndEndsWhenItsModStopsOrClears`,
  `AWordPlaysToTheEndOfItsTimeOverTheResultsAfterItsBattleEnds`,
  `OnlyTheWordIsDrawnOverTheResultsAndAModsFieldHudStaysUnderThem`, `AWordAfterItsBattleIsNotCutByALongHitch`,
  and the review's test.
- c, the words keep the flag, the pooled floats do not. 1 fails: the lane's
  `AFloatOfOneBattleNeverShowsInTheNextThoughNoFrameRanBetween`.

Evidence: `logs/review-red2-{a,b,c}-failed.txt`; `review-red-variant.py` makes each change.

The later merges: 39b9fe275 (B483 and B474 landed) conflicted in `docs/dev-tools.md` only, both sides kept
(the lane's `--selftest-number-ghost` and `--trace-numbers` bullets, B483's `--selftest-walk-model` paragraph);
8fab716a3 (B471 and B473) was clean. In both git merged `ModRuntime.cs`, `ModdingTests.cs` and
`docs/modding.md` by itself: the lane's `_damage.BattleStarted()`, `EndUpdate(_state.Battle, deltaUpdates)`,
`SlotHolders` and trace are all in, next to B483's `_host.PollLeader()`.

## Findings, by the prompt's checks

### 1. 71e6f49a9, the HUD's first read takes listed numbers as ghosts: a real first hit is not dropped

`BattleHudView.ReadPops` sets the ghost read when the battle flag rises; `TrackNumbers` then gives every
number listed a pop that is never drawn, for as long as the game lists it. No real blow can be among them:
the lane's and the review's runs all show the game listing nothing at a battle's first update, and a number
only once someone has struck (in the review's three second battles, which the party does not strike in, the
enemy's own first blow, at bu 152 to 156; bu is the game's updates since the battle began). The read
starts again per battle (`_popInBattle`), and every pop, ghosts included, goes at the battle's end and on a
map or level change. Test added (4d9863fd8): with the ghost and a real 9,999 on the same foe listed
together, in either order, only the blow is drawn and goes on as the same number.

The cause as the lane states it is stronger than the game's source supports. `MsNumberInit` runs once, at
the game's start (`ffx-battle/src/init.rs`, `START_INITS`). `MsNumberGetMem`, the only place the list is
emptied, is called from one place: `MsBattleExe`'s mode-0 path, a battle begun from the field, right after
`MsBattleFree` (which frees the pool at every battle's end too). An event-started battle (mode not 0)
returns at status 5 before it, so there the list is not emptied. So "the game never clears its numbers
between battles" holds at most for an event battle that follows another battle, and no live run has shown
a number carried into a next battle. The comments in `BattleHudView.cs`, `ModState.cs` and two tests said
it; they now say what the source says (15964ec2c, 4d9863fd8). `MsBattleExe` is a hook target, so which
mode the event opcode passes I did not trace.

### 2. 54a3ae54d, mod floats clear at battle start and on slot change: every case is covered

- Battle end, win, flee, game over, back to the title, a load made in a battle: `leftBattle`.
- A room change, a load into another room: `mapChanged` (and B478's `EndBattleTail`).
- A battle's start, with or without a frame out of battle before it: `battleStarted`.
- A mod reloaded or turned off: its draws go with it (`HudClearSeq`, the pruning of stopped models), and
  B478's fix ends the word grace on `UnloadAll`.
- Another monster, or a raised one, in an enemy slot: `SlotHolders` to `BattlerReplaced`.

One gap, not reached in practice: `battleStarted` is a one-frame flag and `Tick` returns before
`HandleTransitions` when the view cannot attach that frame. Then the next battle's floats are not cleared
(words still are, by `_wasBattle`). The same was true in both lanes before the merge. Follow-up 2.

### 3. 38b271860, damage events from this battle's numbers only: one defect, fixed

No number of the last battle is news in the next (the tracker keeps its last in-battle set out of battle),
no state crosses battles but that set, and the trace allocates only while `--trace-numbers` is on. By
reading, nothing in the lane's tick path allocates or closes over a variable when the trace is off.

Defect (15964ec2c): the grace at a battle's start was counted in reads, not in the game's updates. A read
holds one update at most speeds, several at x8 or on a long frame, so there the grace lasted longer than
the game's second (45 updates at x3 on a 60 fps render, up to 120 at x8) and a real blow inside it raised
no `damage` event. `EndUpdate` now takes the read's `deltaUpdates`: 30 game updates at every speed, and
nothing counted out of battle. At x1 nothing changes, which is why the lane's run could not show it.
Test `DamageTrackerGraceIsCountedInGameUpdatesNotReads`: red on the lane's counting.

### 4. e56c8d203, the self-test: it tests what it claims, but cannot tell fixed from unfixed

It now watches the second battle's first 60 game updates, so the enemy's own blow (at bu 152 to 157) is
no longer taken for a ghost (the first version failed on it). It still checks what it says: no game number
and no boss-bars float before anyone has struck a blow. With the game emptying its list at every
field-started battle, nothing is listed in that window on the unfixed player either (by the trace; not run
again on the unfixed player), so its PASS is a regression guard and pictures for the lead, not a proof of
the fix. It does not cover the case the owner most plausibly met (a kill float outliving its death at
speed, the next monster in the slot). Follow-up 3.

### 5. The merge with B478

Both sides kept, and each of the three ways to get their one shared method wrong fails a test (the list
under "What the lead must keep").

### 6. boss-bars `lib/model.lua:784-808`, its own kill float: no stale number is left

A kill float's value is `dealt` (the battle's `damage` events of that slot, 600 ms old at most) or the
fiend's last HP. `battle_start` resets the model, slot reuse resets the slot's cues, and a hit's size is an
HP change of the same holder, never across two. After the lane's fix `damage` events come from this
battle's numbers only, so a number from another battle cannot reach it. Nothing to change.

What remains is the lane's follow-up 1: in the same battle a fiend that leaves with damage on it, within
the 600 ms window, gets a "kill" float of real damage. Right in number, wrong in word, and rare.

### 7. Fail first, pass at head

The lane's fail-first runs are its logs (`logs/red2-test.log`: 3 of 3 failed before 71e6f49a9 and
38b271860). They cannot be repeated at the ffxu-dev base, where the lane's tests do not compile: they use
members the lane adds (`logs/chain1.out` shows that error when the tests once ran ahead of the code). The
review's own new cases were run against the lane's old logic, put back by hand for the run (the grace
counted in reads, no ghost read, the words' clear without the `battleStarted` operand): four tests fail
without the fix. The review's fifth, `AWordOverASlotEndsWhenAnotherMonsterTakesIt`, tests what the lane
already had and was not in that run.

| run | result |
| --- | --- |
| the full filter (see below) at 8fab716a3 | 208 tests: 207 passed, 0 failed, 1 skipped |
| the same at 39b9fe275 and at f602178a4 | 206 tests: 205 passed, 0 failed, 1 skipped, each time |
| the review's four cases without the fix | 4 tests: 0 passed, 4 failed |
| the three wrong methods of the shared method, one run each (39b9fe275) | 1, 5 and 1 failed of 206 |

The full filter is the lane's with `CaptureFloat|CaptureHelper|ModHudFloatWord` added, as the lead asked. The
skipped one is the known `SensorTests.KernelOverkillReadsTheMonsterRecordsStatOverkill` (Ignored).
The lane's filter alone holds 168 of the 208 (the review added five to it); the other 40 match only the
`CaptureFloat|CaptureHelper|ModHudFloatWord` part. Evidence: `logs/review-check3.log`, `review-green3-test.log`,
`review-green3-failed.txt`, the same for `green2` and `green`, and `review-red-test.log`,
`review-red-failed.txt`, `review-red2-{a,b,c}-test.log`. The tree was put back after every red run
(`git status` clean) before the green run and the build.

## Other checks

At 8fab716a3 (ffxu-dev b8b2d27ab merged):

- `tools/unity.sh check`: `FFXU compile ok`, 0 errors (`logs/review-check3.log`).
- `tools/unity.sh build linux64`: `Succeeded (0 errors)` (`logs/review-build3.log`).
- The lane's self-test again, hidden on x-boss, developer save 12, in
  `/data/shared/ffxu-runs/review-gray-damage-ghost` (removed afterwards): `ffx selftest: PASS
  (selftest-number-ghost: no number and no float before a blow in the second battle (carried into it:
  none))`, exit 0, the log scan clean. Trace: the hit at bu 106 (battler 20, 234; the run's one float is
  boss-bars' own for it); the last in-battle numbers `n=0`; the second battle `n=0` from bu 0; its first
  number the enemy's 243 on battler 4 at bu 152, the first `damage` event of that battle, none before it.

The same three passed at f602178a4, before the last two merges (`logs/review-check.log`, `review-build.log`,
`runR-*`), with the same shape of trace (the hit at bu 133, the enemy's 243 at bu 156).

Pictures, not read by this reviewer, 1280 x 720: `.scratch/gray-damage-ghost/pics/review-8fab716a3/` (the run
at 8fab716a3) and `pics/review/` (the run at f602178a4). What each should show:

- `a-hit.png`: the first battle, 234 rising over the struck fiend, its bar under it.
- `b-start.png`: the second battle's start, the shatter, boss bars and no number or float anywhere.
- `b-mid.png`: the second battle a moment on, Aerouge, Kusariqqu and Melusine with their bars, full, and
  no grey number or any float near an enemy.
- `b-menu.png`: the second battle with a command window open, the same, no float.

## Follow-ups

1. The owner's trigger is not reproduced. Two paths could make the picture and both are closed: a number
   the last battle left listed (which needs an event-started battle, by the game's source), and a kill
   float that outlives its death at x3 while the next monster stands under it. If the owner sees it
   again, the bug report with a run started with `--trace-numbers` says which.
2. `battleStarted` is a one-frame flag; a battle serial on the host would make the clear at a battle's
   start sure even when the view cannot attach that frame. Not reached in any run.
3. A self-test that plants the case (a number listed at a battle's first update, a kill float with a
   reinforcement under it at x3) would tell fixed from unfixed; the present one cannot.
4. The HUD's ghost read waits while the Esc menu is open at the battle's first read, and starts again for
   a HUD built in mid-battle: there every number then listed is not drawn for up to its life (a second).
5. boss-bars: a "kill" float for a fiend that leaves with damage on it in the same battle (real number).
6. A real kill float now goes when another monster takes its slot. Before the lane it played on under the
   new one, which is the likeliest maker of the owner's picture. Intended.
7. `RagdollDirector.cs` reads the numbers too (the lane's census): reads only, nothing to do.

The lane's follow-up 2 (when the game calls `MsNumberInit`) is answered under check 1, and its follow-up 3
(B478) by the merge.

## Owner check (for the lead to paste)

B472 grey number under an enemy bar: with boss-bars on, fight the Bevelle Warrior Monks again at x3, with
a 9,999 hit or a kill in the fight before. No grey "-9,999" or any other number under a monster nobody has
hit, neither when a battle begins nor after a kill when the next monster stands in that place; a blow's own
number still rises under the right bar and is gone by the next battle. With Capture Helper on, a capture
word still plays over the results after a battle and goes when the next battle begins.
