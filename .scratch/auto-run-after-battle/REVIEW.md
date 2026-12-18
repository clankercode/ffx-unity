land with follow-ups
reviewed head 31bc49978

# B553 auto-run-after-battle: review

Reviewer: glm-5.4, medium effort. Lane branch `lane/auto-run-after-battle`, worktree
`ffx-unity-wt/auto-run-after-battle`. ffxu-dev was merged twice: `6dc0885fe` (55 commits) at the start
and `31bc49978` (ffxu-dev at `fead165f3`) at the end, both clean. The REVIEW.md commit sits on the
reviewed head.

## Findings and fixes

Each fix is one commit with a red test first where it is code. Tests: `AutoRunUntilTests` (one new
test class section, `0e19be884`, then updated with each fix).

1. **A won battle could end the run.** The results page's windows are message windows (`scripted`)
   and its menu bit sits in the main mask (`menu`), so the host ended the run as "cutscene" or "menu"
   for some battles, and the lane's rule told a battle's page from a chest's gear exchange only by
   what the page carries (party rows, gil, spoils), which is B461's rule with B461's hole: a battle
   that gives nothing carries none of the three and read as a menu. The game's own word for a chest
   (`g_AtelMenuOtakaraFlag`) is not in the snapshot, and `GearFull` does not help (it is set whenever
   the spoils do not fit, so it is on through a battle's whole results page).
   Fix: one rule, `SceneHold.BattleResultsOpen` (the screen is open and either it carries battle
   fields or `SceneHold.Tick` saw the battle flag or the screen within 900 game updates). It feeds
   `ModState.Results`, which is the host's first branch in `PollLoop`, the start's refusal, and the
   "not a menu" input of `SceneHold.ModMenu`. `b2bd85440`, `8420be787`, `9d46f7fcf`.
2. **The driver steered on the results page when the results skip is off.** It read the player's
   Confirm there as "player took over" and ended the run, and its stick could have reached a gear
   exchange's list; it also steered on the battle map in the beat between the battle flag falling
   and the field reloading.
   Fix: the driver stands still whenever the results screen is open in any of its forms
   (`SceneHold.ResultsScreenOpen`) and never steers off a field room (`SceneHold.LoopMaySteer`).
   `b2bd85440`, `8420be787`.
3. **The menu rule had two forms** (`ModRuntime.Tick` and the on-demand `ModRuntime.Read`); the read
   dropped the PC and Esc menus over the results page. Fix: `SceneHold.ModMenu`, called by both.
   `9d46f7fcf`.
4. **Pauses and resumes were not logged with a reason** (the brief asks for each pause, resume and
   end). Fix: `ffx auto-run: paused (battle|results|no player control) update=N`, one
   `still paused (<what>)` when what holds the run changes, `resumed update=N (after <what>, K
   updates)`, and `ended (<why>) for <mod id>`. The strings are built on those edges only: 0 B over
   50 polls running and 50 paused (test). `123955e83`.
5. **The end toast.** The lane's was the fixed text "Auto-run Until: stopped (<why>)" for any mod's
   loop. It is now the host's own form, the mod's name first (`776b71ea5`). My first wording, "auto-run
   stopped (<why>)", was wider than the pickup feed's one row leaves beside a name for five of the
   eight reasons, and the row cut the reason itself ("auto-run stopped (no…"): the full run caught
   it. The toast now reads `<mod name>: auto-run: <why>`, the reason whole for seven reasons; the
   driver's longest ("no path around the circle") is cut with an ellipsis. `10a924b98`.
6. **The lead's finding, both stills reading "Stopped: room change".** From the lane's run log this
   was not the self-test's deliberate end leg and not a battle tail: `window_rem.png` was captured
   (line 1522) before the circle was even planned (1524), `restarts=0`, and there is no `ended (`
   line. The save's own `room_enter` at load stopped a run that never was and wrote its reason over
   "Stopped". Fix in `autorun.lua`: a stop is news only while this mod's run is on, and the host's
   echo of the mod's own stop ("stopped") no longer overwrites the reason the mod noted.
   `12c76448b`.
7. **The self-test** had no fail-fast (a run that died in a battle's tail burned its whole timeout)
   and nothing in the log to tell a battle tail from a room change. It now fails at once with the
   host's last reason and the last shape of the tail (one `ffx auto-run selftest: tail` line per
   change), and takes `running_rem.png` in the field right after the first resumed battle, with the
   run on. `38919dd70`.
8. Docs and headers say what the loop does now (`920fcb4d2`). One test of mine had a wrong fixture
   (one of the region's two fiends at the max is not "captured all"), fixed in `25a4990d2`.

### The brief's questions

- **One rule for every caller?** Yes. `SceneHold.BattleResultsOpen` feeds `ModState.Results`, which
  `PollLoop` and `LoopStart` read. The driver gates on the wider `ResultsScreenOpen` on purpose: it
  must stand still for a chest's exchange too.
- **Other mods reading `menu`:** the only change is that a battle's results page no longer sets it.
  The PC menu and the Esc menu still count over the page, and so do the game's own menus and the
  sphere grid. A mod that stops work on `menu_open` no longer sees the page there.
- **Can `RoomAdvance` miss a real room change?** No. It freezes only during a battle, a map change,
  a scene load, or on a level that is not a field room; the room the game returns to is compared with
  the room before the battle, so a different room still reports a change.
- **A battle lost:** the flag falls with no results tail on the battle map; a menu or a movie ends
  the run at once, otherwise it pauses and ends "no player control" after 900 updates, with a toast.
- **An escape:** the results screen opens on the field level (most flees have an empty page); it is
  the battle's tail by the remembered battle, so the run pauses and resumes.
- **A chest's gear exchange:** no battle within 900 updates and nothing carried, so it is not a
  tail; its menu bit makes it a menu and the run ends "menu" with a toast. A battle's own spoils
  exchange is inside the window: the run pauses and waits.

The last three are from the code and the tests, not from a live run.

## Checks

- `tools/unity.sh check`: "FFXU compile ok", before and after the second merge.
- `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"`: ok; it selects the one changed
  test class, `AutoRunUntilTests` (34 tests).
- **Red on the old code** (the fix commits reverted in a scratch copy), 4 run, 0 passed, 4 failed:
  `BattleMapTailIsNotARoomChange`, `BattleThenResultsPauseThenResumeNeverEnds`,
  `EndReasonReachesTheModWindowAndToast`, `ResultsOpenAloneDoesNotEndAsCutscene`.
- **Red on the lane's rules** (the review's tests before their fixes), 7 run, 1 passed, 6 failed:
  `DriverStandsStillOnTheResultsPage`, `ResultsRuleCoversEveryBattleTailAndOnlyThose`,
  `PauseAndResumeAreLoggedWithTheirReason`, `EndToastNamesTheModAndIsBuiltOnlyAtTheEnd`,
  `WindowSaysPlainStoppedBeforeAnyRun`, `ModStopsKeepTheirReasonAfterTheHostEcho`.
- **Red on the first toast wording**, 3 run, 1 passed, 2 failed: `EndReasonReachesTheModWindowAndToast`
  ("Smarter Autobattle: auto-run stopped (no…") and `EveryEndReasonReachesTheToastWhole`
  ("Smarter…: auto-run stopped (player…").
- **Green**, full filter on `31bc49978`: 603 run, 600 passed, 0 failed, 3 skipped (2 need real
  models, 1 needs the game). `tools/unity.sh test EditMode <filter>` with
  `AutoRun|FieldLoop|ModHost|Modding|WalkModel|AutoBattle|AllocationWindowsRuleTests|UiOrderTests|QuitCodes|SelfTestRetapGuard|FloatSortGuard|SceneHold|SpherePlayback`
  (also in `.scratch/auto-run-after-battle/filter.txt`).
- **One flake, logged:** the full run before that one had `B523WorstProfileOnABigBattleStaysWithinBudgetAndIsFast`
  fail at 134 ms against its 50 ms while my Linux build ran beside it; alone it passed (41.0 ms).
  That budget is tight for a loaded box.
- **The tests call the real rules**, not copies: `SceneHold.LoopMaySteer`, `ResultsScreenOpen`,
  `BattleResultsOpen`, `ModMenu`, `RoomAdvance`, `Tick`, `Clear`, and `ModHost.FitToast` through the
  real `AnswerToast`, with the real bundled mod on the real host. Gap: no test drives the private
  `ModRuntime.Read` with a snapshot, so fix 3 is pinned through the shared rule only.
- `git diff --name-only ffxu-dev...HEAD`: 11 paths, all source, docs and the lane's report; no
  picture, frame, clip or dump. Privacy check clean before every commit.

## Live, on x-left

Hidden run, 1920×1080, developer save 64 (bika02), build `25a4990d2` (the lane with the first
ffxu-dev merge; the second merge came after and has compile and EditMode only).

**Results skip on** (`--auto-battle-results=on`, as the lane ran it): PASS.
`path=1661 maxR=148 battles=3 resumedBattles=3 restarts=0 sawBattle=True level=/map/bika/bika02/
map=137 menuStopped=true f4Stopped=False windowClosed=True clipFrames=0` (the lane's: path 1662,
maxR 149). The new lines, battle 2 of 3: `paused (battle) update=4453`;
`still paused (results) update=5061`; `ffx results: auto battle tapped Confirm at 0xc 0xe 0x18 0x1a;
open for 132 game updates`; `resumed update=5195 (after battle, 742 updates)`; `battle 2 resumed
(path 1220)`. There is no `ended (` line before the deliberate Esc-menu leg.

**Results skip off** (no flag; an automated run defaults it to off): the run held on the page as
designed. The tail reads `resultsScreen=True` from update 3907 to the end, `still paused (results)
update=3907`, no end, `loopActive=True`. The self-test has no Confirm to give a waited-for page, so
it failed by its own clock ("Escape did not open the Esc menu", battles=1, resumedBattles=0). This is
the waited-for leg's only live evidence: the run survives, paused.

**Not run live:** the walk-on leg (`--mods-dir`), a lost battle, an escape, a chest's exchange, a
battle's spoils exchange, and anything on the final head `31bc49978`.

### The stills

In `.scratch/auto-run-after-battle/review/shots-on/`, from the passing run:

- `window_rem.png`: before Start. Tidus stands on the Bikanel sand facing the camera, Rikku behind
  him by the save sphere and a painted ruin. The Auto-run Until window reads State **Stopped** (plain,
  no reason), Region "Bikanel · 0/6 at max", a Start button, the two conditions. Top left the "Auto
  battle" badge and an "Auto Battle (On)" toast.
- `running_rem.png` (new, mid-run, right after the first resumed battle): Tidus runs across the
  dunes with Rikku a step behind him, both mid-stride. The window reads State **Running…**, a Stop
  button, the same region line. Nothing says Stopped or Paused.
- `menu_rem.png`: the Esc menu is open over the blurred field ("Paused", Resume, Saves, Settings …
  Quit; the map card "Sanubia Desert · Central · map 137 `bika02`"). The mod's window is hidden
  under the menu.
- `f4off_rem.png`: after F4 off. Tidus and Rikku stand still together by the fence, the "Auto battle"
  badge is dim with an "Auto Battle (Off)" toast, and the Auto-run Until window is gone.

The logs are `.scratch/xleft/20261218-181107-2121222.log` (PASS) and
`.scratch/xleft/20261218-180404-1835739.log` (skip off).

## Implementer quality (muse-ember)

Good: the rules are small named functions in `SceneHold` with tests first; the room tracking's freeze
during a battle's tail is right and well argued; the docs are thorough; the self-test is a real
player run with stills.

Weak:
- The core rule was in two forms (the tick and the on-demand read) and the content rule was taken
  from B461 with its known hole, without a test for a battle that gives nothing.
- The live runs were only with the results skip on, so the page the player waits on was never seen,
  and that is where the driver's bug was.
- The self-test had no fail-fast and no tail trace, which is also why the stills question could not
  be answered from the lane's log alone.
- Commit subjects are `fix(mods): …` where RULES asks for `lane(<name>): …`.

## Follow-ups

1. **One-update seam.** Between the battle flag falling and the results opening there is one update
   with control back, no results and the level still the battle map (`tail update=5060 …
   level=/btlmap/bika/bika01_a/`). A poll that lands on it would log and fire `resumed`, then
   `paused` a frame later. It did not land on it in this run (five tails). Holding the pause while
   the level is not a field room would close it, and changes a lost battle's path: the lead's call.
2. **A message up on that seam update** would end the run as "cutscene". Not seen live (`msgs=0` on
   every seam); the trace is there to catch it.
3. **The waited-for page has no live self-test leg.** The self-test could tap Confirm itself.
4. **A chest's exchange within 30 seconds of a battle** is read as that battle's tail (the run
   pauses and resumes instead of ending "menu"). In practice taking the stick to reach the chest
   ends the run first. The real fix is the game's chest flag in the snapshot (B461).
5. **Log spam:** `ffx input: FFXU's own input held/let go by the auto-run loop`, 220 lines a run.
6. **B523's timing test** (`B523WorstProfileOnABigBattleStaysWithinBudgetAndIsFast`) measures 41 ms
   alone against a 50 ms budget and fails on a loaded box.
7. **`ModRuntime.Read`** has no test with a snapshot.

## Owner check

In a build: F4 on in a field with random battles, open the Auto-run Until window and press Start.
Before the first Start the State line should read plain "Stopped". Win a battle: with "Skip battle
results in auto battle" on, the circle picks up again after the results; with it off, the line reads
"Paused…" while the page is up and the run goes on after Confirm. Esc, F4 off or a room change ends
it, and the toast names the mod and the reason, for example "Smarter Autobattle: auto-run: menu".
`Player.log` has `ffx auto-run: paused (battle)`, `still paused (results)`, `resumed …` and
`ended (…) for smart-autobattle` for each run.

## Left in `.scratch`

`auto-run-after-battle/review/`: the red and green logs with their XML (`red-on-old.*`, `red-new.*`,
`red-toast.*`, `green*.*`, `flake-rerun.*`, `check*.log`, `build*.log`), `old-behaviour-scratch.patch`,
the two edit scripts, and `shots-on/` with the four stills. `auto-run-after-battle/filter.txt`.
`xleft/`: the two run logs. The x-left folder `review-auto-run-after-battle` is removed; x-boss was
not used.
