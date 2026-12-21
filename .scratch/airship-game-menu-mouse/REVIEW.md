land with follow-ups
reviewed head 3109b50d0 (lane code 3ebb45a39 + 3 review fixes + ffxu-dev 159a3348a merged)

# B587 airship-game-menu-mouse: review (Opus, high)

## Owner asks, checked against the code and tests

1. Hover / click: hover walks the script's own cursor (hiku2100 v7) with the game's Up/Down taps.
   `TapUpdatesIfIdle` makes them quiet after the first step (`CursorWalk`, as in B476). The left click
   only sets a pending pick. The pick is the game's Confirm (0x1c), sent once the cursor reads that row.
   No menu state is written. The 1.5 s wait is safe:
   - The pick fires only when `row == _pendingPick`, so it never confirms another row.
   - It expires after `ClickWaitSeconds`.
   - `Leave()` → `Reset()` clears it on close, room change, pause, focus loss, panels, sub-screens and the
     board.
   - It is only sent when `keysFree` holds and Confirm/Cancel taps are not busy.
2. Right click / mouse Back = Cancel (0x2d) through `PcMenuRouting.MouseBackPressed`, the one rule.
   - Callers checked: BattleMenuView (both), ClickToMoveController, AirshipMapView, MessageView, the
     FFXU menus.
   - Screens that already use right click are claimed first (`RightButtonClaimed`: MapView,
     RoomGraphView, plugin window under the pointer, Sphere Grid), so they lose nothing and nothing
     doubles.
   - On the top menu the press is withheld from the game, so it is never also the game's own right click.
3. Hint "[Right Click]: Back":
   - Shows only after a pointer move on the menu, hides after `CursorPolicy.HideAfter`, and resets off
     the menu.
   - Key-icon badge style; a Classic class of its own.
   - The self-test checks it against every game message window (`TryWindowPanelRect`).
   - FFXU hints have no translation table. This one is English plus badges, like the other hints.
4. Classic: the same host and the same rows (the overlay maths does not depend on the look). Only the
   hint's style changes.
5. Withheld presses: `OnBeforeMousePoll` withholds buttons 0/1 only while `OnTopMenu`. The withhold mask
   clears on release and in `ReleaseHeld`, and `OnTopMenu` drops on every leave path. No stuck button.
6. Native `ffxu_completion_navmap_cursor`:
   - Null out-pointer and game-not-running guards.
   - `NavMapCursor {u32 active, i32 row, i32 last_row}` matches `ffx_unity_completion.h` and the C# int[3].
   - `NavMapCursorRead.Parse` refuses a short, inactive or out-of-range record, and the C# side catches
     `EntryPointNotFound`.
7. Higher panels: the pointer and Back go through `AirshipUiScreen.PointerOverHigherPanel` (B586's
   PanelSortOrder rule). No hand-set sortingOrder.

Per-frame paths: no LINQ and no allocations. The debug log runs only when a tap is sent on a new row.
IL2CPP: no reflection or dynamic code. C# 9.

## Findings and fixes

1. **MessageView doc line of 123 characters** (lane edit; it broke the rule test
   `MessagePagesTests.MessageViewHasNoLinesOver120Characters`, 1 failure in the first run). The B587
   summary had also been put inside B389's `TryWindowRect` summary.
   - Fix: cc1dc894e. Each summary now sits above its own method, and every line is ≤120 characters. The
     existing rule test is the failing test (red before, green after).
2. **A resting pointer pulled the game's cursor when the menu opened.** The host seeded its last pointer
   with NaN, so the first frame on the menu always counted as a move. If the pointer was resting over a
   row when the menu came up (room load, or backing out of Input/Search with the keys), the cursor walked
   away from where the game put it. That goes against the lane's own rule that a resting pointer never
   moves the cursor.
   - Fix: 8118309fe. The move check is now `NavMapTopMenuMouse.Pointer`, which only notes the pointer on
     the first frame after `Reset`.
   - Test `APointerRestingOnARowWhenTheMenuOpensLeavesTheCursorAlone`: it fails with the old seeding
     (mutation run below).
3. **The live check started its steps with `StartCoroutine(Run())`** (RULES, B543): a throw would stop it
   silently, and the run would wait out its limit with no FAIL line.
   - Fix: be504db03. It now uses `SelfTestSteps.Start(this, Run(), selftest-timeout or 240 s, …)`. The
     clip and the quit-after-drain stay as their own coroutines, as in the landed AirshipUiBoardSelfTest.
   - Source test `TheLiveCheckRunsItsStepsThroughTheStepper`: it fails with the old start.

Merged ffxu-dev 159a3348a (docs only) at 3109b50d0.

## Checks

- Native (lane code): `cargo clippy` exit 0.
  - `cargo test`: 1155 passed, 1 failed, 2 ignored. The one failure is
    `headless_real_clock_and_besaid_devsave` (emulated MsEventEffectFree bad access, the Besaid devsave
    flake from B468). It passed when rerun alone, 1/1. Not lane code.
- `FFXU_UNITY_HOST=x-left tools/unity.sh check`: compile ok, both before and after the fixes.
- `check-test-filter --base ffxu-dev`: ok. It selects NavMapTopMenuMouseTests (21 tests).
- EditMode on x-left, filter
  `NavMapTopMenuMouseTests|HintLineTests|PcMenuTests|AirshipMap|IntroSkipHintTests|BattleMenu|ClickToMove|MessageView|MessagePages|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`:
  - Lane head 3ebb45a39 (without MessagePages): 327 total, 325 passed, 1 failed (MessageView line rule),
    1 skipped.
  - Review head 3109b50d0: **338 total, 337 passed, 0 failed, 1 skipped**. The skip is
    `EveryFiendNameInEveryLanguageFitsWholeInATargetRow`, which needs real data.
- Mutation run: fixes 2 and 3 reverted in the working tree (not committed), then `NavMapTopMenuMouseTests`
  run on its own: 21 total, 19 passed, **2 failed**. Exactly the two new tests failed, so each test
  catches its bug.
- No live run: none of the findings needed one. The lane's clips in `evidence/` show hover, click, Back
  and the hint in both looks.

## Follow-ups

- The live check (`--selftest-airship-lang --devsave=108 --airship-top-mouse`) has not run under the
  stepper yet. The next x-left player run or release should run it once.
- Hint text is English, like every other FFXU hint. Translate it when hints get a table.
- The native Besaid devsave flake (`headless_real_clock_and_besaid_devsave`) is still there, already
  tracked from B468.

## Owner check

On the airship, open the NavMap top menu (List / Input / Search).
- Move the mouse over each row: the game's cursor follows with one cursor sound per move.
- Left-click a row: it opens.
- Right-click or mouse Back: it backs out of the list, Input, Search and the top menu.
- "Right Click: Back" shows after mouse use and hides when idle.
- Leave the pointer resting on a row, close the menu with keys, and reopen it: the cursor stays where
  the game puts it.
- Try the same in Classic.
