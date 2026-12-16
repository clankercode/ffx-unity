land with follow-ups
reviewed head 9cad64998

# Review of lane B476 menu-cursor-sound

The implementer's ready head was d8bd4236f (report 69dd28c3c). The review ran on a glm model: counters, traces and
code only. Nothing was listened to and no picture was read.

Rule checked: when FFXU walks the game's cursor for one move of the player's, only the first direction tap keeps the
game's cursor sound (SE 1). The later taps are fed quiet, and each opens a native window of 3 game updates in which
SFX starts with id 1 are dropped.

## Findings and fixes

Six commits. Each fault has a test that failed first; the red lines are under Checks.

1. **The player's own tap could be silent after a walk** (fixed, 9acb47058). Two bugs in `GameInput`:
   - `_holdQuiet[scan]` was set when a quiet tap's hold began and cleared only by `ClearTap` or the next paced tap
     of that key. After any quiet tap of Down, a quick tap of Down by the player (pressed and let go between two
     frames) was fed quiet: no cursor sound, until a driver sent another tap of that key.
   - `ReleaseHeld` dropped the tap queue but left the dropped taps' quiet bits, so of two ordinary taps queued after
     a released walk the second was fed quiet.

   The quiet now ends with its hold, and `ReleaseHeld` clears both arrays. Nothing the player drives directly is fed
   quiet any more: the quiet flag is computed only inside a walk (`_walk.Quiet(CursorWalk.MovesCursor(scan))`).

2. **Census gap in the sphere grid** (fixed, 5fae94398). The lane's `CursorWalk` in `SphereGridDriver` covered the
   node route only. A use sphere request taps the command card's row, walks the sphere list, then walks the node
   route: the row taps were ordinary taps, so one request played the cursor sound 1 + list rows + 1 times. A move
   answered No on the game's card played it twice. A clicked list row played it once per row of the walk.

   A request is now one walk across its screens (`PanelTap`, `PanelStep`): at the command card, the sphere list,
   the confirm card and the clicked list rows. Every wheel notch stays one move of the player's and sounds.

3. **The hook outlived the game** (fixed, 01d479598). A window that was open when the game stopped stayed open for
   what ran after it (a reload, a quit to the title). `Game::stop` calls `cursor_sound::reset()` now, as it calls
   every other module's reset. The same commit gives the hook the tests it lacked (below) and the trace level `all`.

4. **Test isolation** (fixed, 202fc2f39). The lane added `GameInput.QuietTapsFed`, a run-time counter, but
   `StaticTablesGuard` still watched it for its values, so the first test to feed a quiet tap failed after its last
   assertion. The guard lists it with `PressesSent` and `WithholdPending`, watched for identity only.

5. **Missing pins** (63b10bdbd, green before any change): the gil panel's walk to an amount; `CursorWalk`,
   `MenuList`'s pump and `GameInput`'s queue of a walk's taps allocate 0 B per frame (alloc-window rule test).

6. **Live evidence was the shop's counters only** (9cad64998). The gil self-test now checks the rule over each walk
   it makes and prints the hook's counters; the sphere grid self-test logs taps and counters per driver run and in
   its PASS line. `docs/dev-tools.md` has `FFXU_CURSOR_SOUND_TRACE=all`.

## The check list

**(1) The native hook.** It drops SFX starts (commands 0x33, 0x34, 0x35) with id 1 only, and only while a window is
open. Every other command goes to the original with its arguments and return value untouched (test through a real
`Exec` chain). The window counts game updates, not frames or time: the update of the quiet tap and two more. A
walk's taps are held 2 updates with a 2 update gap, so the window has ended before the walk's next tap.
- x2, x4, up to 16 updates a frame: each quiet tap is fed in its own update and its window covers that update and
  two more (native tests; EditMode at 1, 2, 4, 8 and 16 updates a frame).
- Paused: no update passes, so the window waits for its three (native test).
- A walk that ends early, a room change: nothing is held. The window ends by itself within 3 updates, and the taps'
  quiet flags go with the hold (finding 1).
- Asked again while one is open: the later end wins (native test).
- Thread-safe: the window is behind a mutex and the counters are atomics; many threads ask and judge at once (test).
- Reload, quit: `Game::stop` resets it (finding 3). No test stops a whole game: `stop` is where every module's
  reset is called and each is tested at its function, as this one is.
- Native tests: 12 in `cursor_sound::tests`. At the ready head they were 6, all on the window rule.

**(2) The census.** `CursorWalk` has 15 users: `ArenaDriver`, `AimWalk`, `BattleEndView`, `GilPanel`,
`BattleMenuView` (the reserve list), `AbilitiesDriver`, `EquipmentDriver`, `ExtraMenusDriver`, `ItemsDriver`,
`OverdriveDriver`, `FormationDriver`, `MenuList`, `PartyPickerDriver`, `ShopDriver`, `SphereGridDriver`. Every
quiet tap in `Runtime` is fed at a `_walk.Quiet(...)` step of one of them; the only gap was the sphere grid
(finding 2). Confirm, cancel, wheel notches, pad and key presses and mouse clicks are never fed quiet.

**(3) The rule itself.** First tap loud, the walk's others quiet: `TheFirstAnsweredDirectionTapSoundsAndTheWalksOthersAreQuiet`.
A move that crosses to another page is still one: `AMoveThePlayerSeesOnAnotherPageStillCountsOnce`. A walk to the row
already under the cursor sends no tap, so no sound: `ARowAlreadyUnderTheCursorIsNoWalkAndSoNoTap`. Confirm and cancel
sound after a cursor move: `ConfirmAndCancelAreNeverQuietEvenAfterTheCursorMoved`. A new walk sounds again.

**(4) Live on developer saves, with the hook's counters at x1 and x2.** Under Checks. Two of the four ran: the gil
panel and the sphere grid. The results exchange ran once: its self-test taps once per move, so nothing to drop.

**(5) Cost and allocation.** `CursorWalk` is a struct of ints with no field of a reference type; a walk allocates
0 B per frame in steady state (`AWalkOfTheCursorAllocatesNothing`, `PollWithAWalkInFlightAllocatesNothing`). The
hook is a mutex lock and a compare when the game starts SE 1. Not profiled in a live player.

## Checks

On 9cad64998:

```
CLIPPY OK
NATIVE TEST OK
native suites: passed 1025 failed 0 ignored 4
BUILD OK
INSTALL OK
Installed unity/FFXUnity/Assets/FFXU/Plugins/Linux/x86_64/libffx_unity_core.so, built at 9cad64998
FFXU compile ok
TEST EXIT 0
result="Passed" total="424" passed="424" failed="0" skipped="0"
FFXU build linux64: Succeeded (0 errors)
```

The EditMode filter was the prompt's (Shop, MenuList, FieldMenu, PartyPicker, Formation, Arena, Reserve, AimWalk,
GilPanel, SphereGrid, BattleEnd, CursorWalk, CursorSound, QuitCodes, SelfTestRetapGuard, FloatSortGuard,
AllocationWindowsRuleTests, UiOrderTests).

Red, before the fixes (EditMode):

```
red1: TEST EXIT 8, total="30" passed="21" failed="9"
  CursorSoundInputTests.APlayersOwnTapOfTheKeyAfterAWalkIsTheirs
  CursorSoundInputTests.APlayersOwnTapOfTheKeyAfterAWalkWasReleasedMidTapIsTheirs
  SphereGridUpgradeTests.PanelRowWalkOfFiveRowsSoundsOnce
  SphereGridUpgradeTests.PanelRowWalkOfATwoColumnListSoundsOnce
  SphereGridUpgradeTests.MoveRequestAnsweredNoOnTheGamesCardSoundsOnce
  SphereGridUpgradeTests.UseSphereRequestSoundsOnce
  and three pins that carried the guard's AfterTest failure (finding 4): QuietTapsFed[208] is 0, was 2
red2: TEST EXIT 8, total="17" passed="14" failed="3" (the third input test added, the fix not in)
  CursorSoundInputTests.APlayersOwnTapOfTheKeyAfterAWalkIsTheirs
  CursorSoundInputTests.APlayersOwnTapOfTheKeyAfterAWalkWasReleasedMidTapIsTheirs
  CursorSoundInputTests.OrdinaryTapsSentAfterAWalkWasReleasedAreNotFedQuiet
green: input total="72" passed="72" failed="0"; sphere grid total="7" passed="7" failed="0"
```

The four sphere grid failures of red1 name the taps (one sounding tap expected):

```
a clicked row five rows down:    taps 0xd0, 0xd0, 0xd0, 0xd0, 0xd0                      But was: 5
a clicked row of a two-column
  list:                         taps 0xd0, 0xd0, 0xcd                                    But was: 3
a use-sphere request:            taps 0x1c, 0xd0, 0x1c, 0xd0, 0xd0, 0xd0, 0xd0, 0x1c,
                                      0xd0, 0x1c                                                But was: 6
a move answered No:              taps 0xcb, 0xcb quiet, 0xcb quiet, 0x1c, 0xd0, 0x1c     But was: 2
```

The native reset test, run after the review with `reset()` made a no-op, then the file as committed (byte for byte;
`git status` clean under `native/`):

```
with the no-op: test result: FAILED. 10 passed; 2 failed; 0 ignored; 0 measured; 915 filtered out
  a_reset_closes_the_window_the_last_walk_asked_for ... FAILED
    assertion failed: no window is open any more  left: Window { until: 3, asked_at: 0 }
  the_hook_drops_the_cursor_sound_in_a_window_and_passes_everything_else_on ... FAILED
as committed:  test result: ok. 12 passed; 0 failed; 0 ignored; 0 measured; 915 filtered out
```

Live, x-left headless, developer saves, player built at 9cad64998 (long lines are wrapped):

```
gil x1, full run (--selftest-gil --devsave=109 --battle=34,0,0 --party=01000405ff020306):
  ffx selftest gil: PASS stray Enter at 0 held back (held 1, entry still open at 0)
  ffx selftest gil: PASS keys: shown 1, the game took 1 (464275 → 464274, next entry's gil held); panel confirms 0,
                    last -1
  ffx selftest gil: PASS mouse: walk to 1234: 10 click(s), 16 taps; cursor sounds played 1, dropped 15,
                    quiet windows 15
  ffx selftest gil: FAIL — timed out in round Max phase 0 (mouse)
gil x2, full run (--speed=2): the same four lines
gil Max alone, x1 and x2 (--gil-start=Max):
  ffx selftest gil: PASS max: walk to 464275: 1 click(s), 6 taps; cursor sounds played 1, dropped 5,
                    quiet windows 5
  ffx selftest gil: PASS max: shown 464275, the game took 464275 (464275 → 0, save gil after the battle, less 0 won);
                    panel confirms 1, last 464275
  ffx selftest gil: PASS — bribe not reachable; refused 0, walk taps 6, cursor sounds played 13, dropped 5,
                    quiet windows 5, held 0
sphere grid upgrade, x1 and x2 (--grid-long):
  ffx selftest sphere-grid: PASS (upgrade pass: nodes=828 links=834 sweepStarted=True litDelta=1);
                    direction taps fed 10, cursor sounds played 10, dropped 6, quiet windows 6
sphere grid stock, x1:
  ffx selftest sphere-grid: PASS (stock pass: extraChips=11 heldNonBasic=12 used=0x2055 count=1->0 shots=0);
                    direction taps fed 18, cursor sounds played 11, dropped 14, quiet windows 14
sphere grid mouse, x1:
  ffx selftest sphere-grid: PASS (mouse pass: lock=#158 empty=#116 sweep=#660 (lights=89, short=False) shots=0);
                    direction taps fed 23, cursor sounds played 19, dropped 15, quiet windows 15
shop cursor-sound, x1:
  ffx selftest shop: PASS (16 moves, 37 taps fed, 16 cursor sounds (33 dropped), 0 presses off)
```

How to read the counters. `played` counts every SE 1 the game starts, and the game starts SE 1 for its confirm and
decide actions too, which the lane leaves alone. So the test is per driver run: taps fed minus dropped is 1 for every
run of two or more taps (mouse: 2 taps 1 dropped, 5 and 4, 11 and 10), and per walk: the gil walk of 16 taps and the
Max click of 6 taps each played 1 and dropped the rest. The gil full run at x1 first stopped at the 240 s limit of
the first batch (`RUN EXIT 124`); with 480 s it runs to the FAIL above.

The trace (`--cursor-sound-trace`, level 1) of the upgrade run at x1 agrees: the move walk played at update 418 and
dropped at 425, 432 and 439; the Use row tap played at 495 and the list walk dropped at 503, 510 and 517.

**Two FAILs that are not the lane's.** Both are on the pre-lane player too (progress build 221: `ffxu-dev`
1afc1bf48, which is the lane's base b65ecb85e plus 28 commits that touch neither self-test), run the same way:

```
pre-lane player, gil full run:
  ffx selftest gil: PASS mouse: shown 1234, the game took 1234 (464274 → 463040, save gil after the battle,
                    less 0 won); panel confirms 1, last 1234      (no counter lines there)
  ffx selftest gil: FAIL — timed out in round Max phase 0 (mouse)
lane's player, results exchange (--selftest-gear-exchange --devsave=79 --battle=17,0,1):
  ffx gear-exchange: live check heldRecords=154 visibleRows=6 ... scroll=0->14 cursor=0->2 problems=1
  ffx gear-exchange: FAIL (live-initial: held row 5 (561) overlaps ↓ more (560))
pre-lane player, the same:
  ffx gear-exchange: FAIL (live-initial: held row 5 (561) overlaps ↓ more (560))
```

The gil self-test's full run gets no second battle in round Max: `battle over (round Max); developer save 109 again:
queued`, then `err no battle after 600 updates (asked 1 times)` until it times out. No taps of the lane are in that
path. The results exchange opened and took its taps with the lane's player: the self-test taps once per move (its
confirm taps during the battle, then Down twice), and all 10 SE 1 starts were played and none dropped.

Not run: the reserve list live (no self-test of it in `docs/dev-tools.md`); nothing listened to; the trace level
`all` was not exercised live; no profile of the hook in a live player.

## Follow-ups

Kept from the report:
- Counters only: nothing was listened to, no picture judged (GLM).
- Results exchange, sphere grid, gil panel, reserve list: EditMode only, no live run. The review ran the gil panel
  and the sphere grid at x1 and x2 and the results exchange once (above); the reserve list has no live run.
- L1/R1 member switches keep the game's sound; their SE was not checked.
- No allocation measurement of the `GameInput.Poll` change. The review has an EditMode pin for it (`Poll` allocates
  nothing with a walk in flight); not measured in a live player.
- Lua has nothing to hold here (input and sound plumbing).

From the review:
- The gil self-test's full run (lane B374) cannot get its second battle in round Max on developer save 109, on the
  pre-lane player too. The Max round passes alone (`--gil-start=Max`). Not this lane's.
- The results-exchange self-test (lane B386) FAILs on x-left headless at 1280x720: `held row 5 (561) overlaps ↓ more
  (560)`. On the pre-lane player too. Not this lane's.
- `tools/xleft.sh sync <dir>` prints the worktree's build stamp (9cad64998) when another player was synced (221
  ran). The label is wrong; the run is right.
- `SphereGridDriver`'s abort and back-out taps (`BackOutTap`, `StepBackToBrowse`, `Recover*Abort`) stay loud: each
  is one tap per request. Not changed.
- The game starts SE 1 for confirm and decide actions too, in the sphere grid and the gil panel. They count as
  played and are not touched. If they should be quiet inside a request, that is a new rule.
- A burst of clicks on the up arrow during the gil walk (10 clicks, 16 taps) is one walk and sounds once.
- A pad or key press within about 2 updates of a quiet tap's edge can be lost in the tap queue's hold and gap.
  That is `GameInput`'s hold rule and older than the lane.
- A test that stops a whole game would pin the reset on stop end to end (finding 3).

## Owner check

**One cursor sound per move** (lane B476 `menu-cursor-sound`). Open any long list of the game's menus (a shop, a
page of the PC menu, the sphere grid, the gil panel) and make one move that passes several rows: click a row far
down the list, click Max when Yojimbo asks for gil, or click a far node in the sphere grid and confirm. Before: the
game's cursor sound played once for every row the cursor passed (selling a whole stock: 49 sounds for 16 moves).
Now: the game's cursor sound plays once for the move. The sound of the confirm that follows is still there. Your own
taps on the keys or the pad each sound once, also right after such a move. No other menu sound changed.

The shop self-test says it in one line: `ffx selftest shop: PASS (16 moves, 37 taps fed, 16 cursor sounds (33
dropped), 0 presses off)`.

## Left in .scratch

- `.scratch/menu-cursor-sound/`: the implementer's evidence and this file.
- `.scratch/menu-cursor-sound-review/`: the review's scripts, red and green EditMode results, native and Unity logs,
  the x-left outputs and copies of the player logs (8 MB).
- `.scratch/xleft/`: the player logs of the runs (the implementer's three and the review's).
- Nothing is left on the boxes: the review's two run folders and the lane's default one (which held only a sync of
  the review's) are removed; the clean step run from x-boss finds nothing at those paths either.
