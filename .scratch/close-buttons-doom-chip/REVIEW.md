land with follow-ups
reviewed head f2d2baf68

# Review of lane B387 close-buttons-doom-chip (glm-5.4, medium)

Lane head as the implementer left it: ebfb208c7. This review added, on `lane/close-buttons-doom-chip`: 753c0b8a7
(merge of ffxu-dev at 1818f3407), fb8662b2f (one fix with its tests and a docs line), f2d2baf68 (merge of ffxu-dev at
000997405, 60 commits on; clean, and none of the lane's files changed under it), then this file. Logs and the results
XMLs are the `rv-*.log` and `unity-EditMode.*.xml` files in `.scratch/` (untracked).

## Findings

1. **Fixed (fb8662b2f): the Scan X tapped Confirm on every click, whatever the game's window was doing.**
   `SensorView.ClickScanClose` queued one Confirm per click, gated only by the window being shown, and FFXU shows the
   window through the game's states 2 to 6. The game gives that window a state machine of its own
   (`TOBtlCtrlLibraWindow`, `crates/ffx-system/src/tolib.rs` in upstream ffx-rust): 1 sets a timer of 0x14; 2 slides
   the window in (one step an update) and 3 is one update, and neither reads a key; 4 is the only state that reads
   Confirm (trigger bit 0x20 of `0x025d09d4`), and a Confirm there starts the slide-out (5; an event sets 6); 7 and 8
   return to 0. So, by reading:
   - a click in the first ~20 updates of the window queued a Confirm the window never read: the X did nothing and the
     player had to click again. That is the click a player makes as the window comes up.
   - a second click while the window slid out queued a second Confirm the window no longer reads. The trigger word is
     one update's, and other battle controls read the same bit (`to_btl_get_std_pad`, `to_btl_get_main_pad`, the
     message window's `func_pad_message_normal`), so it could land on whatever the battle shows next. Read, not run.
   Now the X sends one Confirm per showing of the window, and only in state 4: a click while the window slides in is
   kept and answered on the frame the game is first seen in state 4 (`RenderScanAt`), a click while it slides out
   sends nothing, and nothing carries over to the next showing (the state only rises within one; a window seen down,
   sliding out or with its state gone back clears the latch). If the game is still in state 4 a second after the X's
   Confirm, that tap never reached it (the window closes on its next update; losing the window's focus clears queued
   taps), so the X answers again. The scan state was already on the wire (`SensorState.ScanState`); no native change.
   The button takes no focus (as the lane had it) and sends no key of its own, so keyboard and pad are unchanged.

2. **Doom chips: correct by reading.** The count is B375's read (`BattleStatuses.DoomChipCount`:
   `BattlerInfo.DoomCounter`, `+0x5c8`, with the Doom bit and `HasStatusCounters`), from the same snapshot as the
   status mask. Both chip sites key their redraw on the count (`SensorView._doomCountCache`,
   `BattleMenuView.TargetStatusStrip._doom`) and on the mask, so the Doom chip goes with its bit when Doom ends or
   the row shows another battler, and every other status keeps its own label (`ChipText` special-cases Doom alone;
   B375's badge texts are untouched). A battler that dies is covered by the game itself: its death path calls
   `MsClearStatus`, which zeroes `+0x616` (`ffx-battle/src/death.rs`), so the bit is gone before the next snapshot.
   Texts come from a 256-string table made once (`DoomChipLabels`); the lane's zero-allocation checks cover both
   sites on a steady frame and on a count tick (`BattleStatusChipTests`), and `OverkillSteadyAimFrameAllocatesNothing`
   still covers `RenderScan`'s steady frame with this review's per-frame compares in it. One note: `ShownMeta` (the
   self-test's summary string) is built from the mask only, so on a tick it reads `Doom` where the pill reads
   `Doom (N)`; the `ffx sensor:` log line cannot show the count.

3. **Bug report: correct by reading.** `Submit` and `Cancel` both check `_state != State.Open` before doing anything,
   so a double click on Save saves once; both buttons are `focusable = false` (B135: only the field may hold the
   focus, so the field keeps every key); `BoxKeys` is untouched, so Esc and Ctrl+Enter run as before and call the same
   two methods as the buttons. While the box is up its layer covers the screen (`pickingMode = Position`) and the
   game is held, so no click on Save or Cancel reaches the game.

4. **USS and layout, by reading.** The Scan window is `position: absolute; left: 50%; width: 720px; max-width: 90%`
   with `translate: -50% 0`: centred and the same width at 16:9 and at 21:9, so its X (the last child of the head
   row, `flex-shrink: 0`, after a name with `flex-grow: 1; flex-shrink: 1; min-width: 0`) sits at the window's top
   right at either aspect; no aspect-specific rule touches `.scan-*` or `.pc-report*`. The layout test lays the real
   sheet out at 1280x720 in both looks: a 28 px square, flush with the window's right edge, inside the head row, the
   name over 200 px. Remastered: `Button.scan-close` with its own `:hover` and `:active`. Classic: `.scan-classic
   Button.scan-close` ties with the Remastered `:hover` and `:active` rules and comes later, so it wins; Classic has
   a `:hover` of its own but no `:active`, so a pressed Classic X keeps its hover colour (the Classic field Back
   button, B350, has a pressed rule). The report box: 540 px wide (86% at most), one row with the help line
   (`flex-shrink: 1; min-width: 0; white-space: normal`) and two buttons that cannot shrink (64 px at least), so the
   line and the buttons fit at 1280x720.

5. **Note, not fixed: the raw click on the X also reaches the game as mouse state**, as a click on any FFXU battle
   widget does: `GameInput.Poll` forwards the mouse before the panel's click event runs, so the button's callback
   cannot withhold the press (`WithholdMouseButton` works only from code that runs before the poll; click-to-move
   hooks `BeforeMousePoll`). By a grep of the ported battle code nothing in it reads the mouse outside the
   device setup (`m5a_input.rs`); the mouse is read by the field menus, the sphere grid and the Iggy screens.
   The owner check below would show it if the click also picked a command.

6. **Nit, not fixed:** the comment above `Button.scan-close` in `ffxu-battle.uss` cites owner report 1204; the X is
   report 1444 (1204 is the Doom chip).

## Tests

- **Red, before the fix** (`rv-red.log`, `unity-EditMode.ZrCvuXim.xml`; the new tests with only a `ClickScanCloseAt`
  seam that called the old code): `ScanX|AnEarlyClickOnTheScanX`, 6 tests: 2 passed, 4 failed, each on its own
  first assertion (a double click sent two Confirms; an early click sent one at once; a click while the window slid
  out sent one; an early click was kept for the next showing). Compile: 0 `error CS`.
- **Green, after the fix** (`rv-green2.log`, `unity-EditMode.Rb9CRFhf.xml`), filter
  `ScanX|AnEarlyClickOnTheScanX|ScanWindowHasAnX|SensorOverkillLayout`: 10 tests, 10 passed, 0 failed. New in
  `SensorTests`: `ScanXSendsOneConfirmPerShowingOfTheWindow` (double click, states 5 and 6, the next showing, the
  second after which the X answers again), `ScanXClickedWhileTheWindowSlidesInIsAnsweredWhenTheGameReadsConfirm`,
  `ScanXStaysQuietWhileTheWindowSlidesOutAfterAKeyClosedIt`,
  `AnEarlyClickOnTheScanXIsNotKeptForTheNextShowingOfTheWindow` (these four were the red ones) and
  `TheScanXsButtonDoubleClickTapsConfirmOnce` (the button's own Clickable, the real clock; added with the fix, so it
  has no red run). `ShowScan` renders the window in a given state of the game's machine at a given time. The first
  green run (`rv-green.log`, `unity-EditMode.8A0bOoiz.xml`: 9 tests, 8 passed, 1 failed) had one of them mix the
  real clock with a made-up one; that is what `RenderScanAt` and one explicit clock per test are for.
- **Not covered**: the game itself. No player run was made (the prompt needs none): that the window reads no key in
  states 2, 3, 5 and 6, and that its slide-in is 0x14 updates long, is read from its code, not timed.

## Checks

Both on f2d2baf68, after the second merge.

- `tools/unity.sh check`: exit 0, `FFXU compile ok`, 0 `error CS` (`rv-check.log`).
- `tools/unity.sh test EditMode "BattleStatus|BattleHud|Sensor|BugReport|Badge|BattleMenu"`: exit 0
  (`rv-final.log`), `unity-EditMode.YeYXym4L.xml`: 113 tests, 112 passed, 0 failed, 1 skipped
  (`SensorTests.KernelOverkillReadsTheMonsterRecordsStatOverkill`, which needs the game folder: the implementer's
  one skip too). 0 `error CS`.
- `python3 -I tools/check-privacy.py`: clean before the fix's commit.

## What the fix changes for the player

Clicking the Scan window's X now always closes the window once: an early click is answered as soon as the game takes
the key, a double click sends one Confirm, and a click while the window is going away does nothing. Keyboard and pad
are untouched: the game read their Confirm for the window in state 4 only, before and now.

## Follow-ups

1. Owner check to add: Scan: click the X the moment the window appears (it closes once the game takes the key);
   double-click it (one close, and no command picked under it); `Doom (N)` on the party list and the target box,
   gone when Doom ends or the battler falls; Insert: Save and Cancel.
2. Pressed colour, for a player to look at: the `:active` rules of `Button.scan-close` and `Button.pc-report-btn`
   may never apply if Unity's default theme's `.unity-button:hover:active` outranks them (not verified: the theme is
   not a loose file here). If so it is class-wide (`.ops-close` and the other buttons alike): raise those rules'
   specificity in one small lane. The Classic X has no pressed rule at all (finding 4): add
   `.scan-classic Button.scan-close:active` there.
3. `--selftest-sensor=scan` could assert the Doom chip's count; `ShownMeta` does not carry it (finding 2).
4. A 21:9 pass in `SensorOverkillLayoutTests` is cheap if wanted (the panel size is explicit); by reading nothing
   changes with the aspect.
