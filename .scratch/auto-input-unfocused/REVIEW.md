land with follow-ups
reviewed head 5c5cac951

# Review of lane B332 auto-input-unfocused (bug 1321)

The lane lets FFXU's own input go on while another window has the focus: the Sphere Grid sweep, the cloister skip,
auto Tech Copy, the opening's logo skip and a load's way out of the game's menus keep an `AutoInputHold` that takes the
host's auto-input hold (lane B322) while they run. The design holds. Three things were wrong around the new
"switch FFXU's own input off when the UI's tick fails twice" and are fixed in four commits on top of the reviewed head;
none of them changes what the player sees when nothing fails.

## Findings and fixes

1. **The switch-off tripped on the wrong count and never came back (important; fixed in 7447d53ac and ef6db082b).**
   `Ui.LateUpdate`'s catch asked `_reportedFailure`, the once-only flag of lane B130 that `PlaceFollowers` (the
   battle's followers) shares with the tick. So one exception of the followers' and later the tick's *first* switched
   FFXU's own input off for the rest of the session, and so did two tick exceptions hours apart. The exception that
   did it was never logged, nothing said so in the log, and F12's input line read "auto input off" as if no run was
   going. From then on every cutscene skip and sweep in an unfocused window stalled again (bug 1321's symptom) until
   the game was restarted: `AutoInputHold` takes a hold again after a drop, but `HoldAutoInput` refused it for good.
   - 7447d53ac: the host keeps the count itself. `UiTickFailed` is true only when the tick before it failed too, with
     none running cleanly between. `UiTickBegan` lets the input come back after `AutoInputRecoveryTicks` (60) clean
     ticks. F12's input line says `auto input switched off (the UI's tick failed)`.
   - ef6db082b: the UI's tick is wired to it. Each tick tells the host it began, first thing in its `try`, so a room
     load's early returns are clean ticks and a slow frame is nothing (the rule counts exceptions, not time). The catch
     asks `UiTickFailed()` and no longer looks at the once-only flag. The tick that switches the input off is logged
     whatever was logged before it; a failure that stands alone is still logged once, as B130 had it. The two log lines
     name the count (`... it comes back after 60 clean ticks`, `... allowed again (... for its last 60 ticks)`).
   - Why it cannot trip in normal play: it takes two exceptions in two consecutive UI ticks. One exception, or
     exceptions with a clean tick between, switch nothing off (the views all tick again, so each run lets its own hold
     go). A failure that goes on keeps it off and quiet; when the ticks run clean again it comes back by itself, with
     a line in the log. The lane's rule that a tick which fails again "may never pump a view after its line" is kept.

2. **The cutscene skip never asked again after the host dropped its hold (minor; fixed in 92ea6f4be).** The skip of
   lane B322 kept its hold by an edge of its own, a bool: once it believed the hold taken it never asked again. The
   host now drops every hold on the way to the switch-off (finding 1), so a skip that went on through it sent no
   Confirm tap from then on in an unfocused window. The skip asks through `AutoInputHold.Sync` now, as every other
   owner does: asked again on its next tick, given back when the skip ends and when the view ends, the same name in
   the host's log lines and the same `SkipInputHeld` for the live check.

3. **The logo skip's hold stayed under the PC menu (minor; fixed in ac8cceb53).** `Ui` does not tick
   `OpeningView` while `Pause.Blocking`. A logo skip that held the auto-input when the PC menu opened kept it for as
   long as the menu stayed open: the game told its window was active and the unfocused frame limit lifted, with nobody
   sending the logo's Start. The tick the view does not get now lets the hold go (`OpeningView.NotTicked`), and the
   view's next tick takes it again if the logo is still being skipped.

4. **Nits, left as they are (whitespace only):** the `return false;` of `CloisterView.TickCore` (about line 447) is
   indented one step too far, and `SphereGridView.Pump` (about line 832) has an extra blank line.

## What was checked and is right

- **No hold left behind.** Every owner asks each tick it goes, and lets go on every way out:
  - Sphere Grid: `SphereGridView.Pump` runs on every UI tick, blocked or not; closed, gone or blocked it cancels the
    driver and syncs; the driver gives up after 20 s per goal, 120 s per sweep and 10 s without progress; the view's
    close and `Dispose` release.
  - Cloister skip: `CloisterView.Tick` syncs on its own result each tick, blocked or not; Confirm is sent only while
    `CloisterRules.SendsInput` says so; `Dispose` releases.
  - Auto Tech Copy: synced once per game update from the match record; the native core holds Confirm for at most 24
    updates and a match that ends clears the record.
  - Logo skip: held only on the project logo while it is being skipped; released when the map is revealed, on
    `Dispose`, and since ac8cceb53 on a tick the view does not get.
  - A load's way out of the menus: `SaveController.TickPending` syncs before its first early return; `LoadWait` acts
    with a 30 s limit; the route backs out of menus and never presses a choice of the player's.
  - The cutscene skip: asked on its tick, its start, its cancel and `Dispose`.
  - The host: `Fail` and the switch-off call `DropAutoInput`, which empties the set and releases what was held;
    `StopGame` clears it. Quit to title and F7 go through those or the views' `Dispose`.
- **The player's input stays gated.** `GameInput.Poll` sends keys, mouse and pads behind the player's gate only; only
  FFXU's taps use the second gate. The four commits change hold bookkeeping and nothing in `GameInput`. Tests:
  `OnlyFfxusGateOpensThePlayersKeysStillWait`, `CutsceneSkipAutoInputTests`.
- **Runs that should not go on still wait.** The census in the report matches `Ui.cs`, `PauseView.cs` and
  `SaveController.cs`: click answers (a list's walk to a row, a tab or a button's one tap, bounded to about two
  seconds by their drivers), click-to-move, the intro-skip hint's single Start tap, the bug report's self-test taps
  and Lua mods send no hold. One thing the census does not list is in follow-up 6.
- **No per-frame allocations.** `AHoldThatStaysAllocatesNothingFrameAfterFrame` (AllocCounter) covers a hold that
  stays; `UiTickBegan` is two integer steps; `AutoInputHold.Sync` and `Release` allocate nothing on the tick that
  changes nothing.

## Checks

`tools/unity.sh check` is judged by its `FFXU compile ok` line and no `error CS`; the tests by the result XML. Logs are
in `.scratch/auto-input-unfocused/logs/` (`rgate-*.out`, `rgate-*.log`, `rlive.out`).

| Run | Tree | Result |
| --- | --- | --- |
| r0 | de9b9f80a (ffxu-dev and the prompt on the reviewed head) | compile ok; EditMode filter 323/323 |
| r1 | after 7447d53ac | compile ok; 327/327 |
| r2, r3 | before ef6db082b, its test in | 1 failed of 328: `TheUiTickSwitchesTheInputOffOnlyWhenTicksFailInARow` ("the UI's tick tells the host it began": `UiTickBegan` is not in `Ui.cs`) |
| r6 | after ef6db082b | compile ok; 328/328 |
| r7 | before 92ea6f4be, its test in | 1 failed of 329: `TheCutsceneSkipTakesItsHoldAgainAfterTheHostDroppedIt` |
| r8 | after 92ea6f4be | compile ok; 329/329 |
| r9 | before ac8cceb53, its tests in | 2 failed of 330: `TheLogosHoldGoesWhileThePcMenuKeepsItsViewFromTicking`, `TheLogosSkipHoldsOnlyWhileTheLogoIsBeingSkipped` |
| r10 | after ac8cceb53 | compile ok; 330/330 |
| final | ac8cceb53, the review prompt's whole filter | compile ok; 330/330 |

EditMode filter: `SphereGrid|Cloister|Blitz|PauseHolds|Focus|CutsceneSkip|BackgroundPower|GameInput|AutoInputRun|Opening|LoadAnywhere|SaveController`.

**Planted faults** (each fix reverted in the working tree by `.scratch/auto-input-unfocused/tools/rplant.py`, the lane's
class `AutoInputRun` run, then `git checkout`; nothing planted was committed):

| Plants | Meaning | Result |
| --- | --- | --- |
| p1: R1 R2 R5 R6 | switch keyed on the once-only flag; no tick told; logo hold kept under the menu; skip on an edge again | 3 failed of 24 (the wiring test, the logo test, the skip test) |
| p2: R1 alone | the original fault of finding 1 | 1 failed of 24: the wiring test ("the switch is the host's count of ticks that failed in a row") |
| p3: R3 R4 R7 | every failure counts as in a row; back at once; F12 line silent | 3 failed of 24: the in-a-row test, the come-back test, the F12 line test |

**Live, x-left** (windowed, developer saves only, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/auto-input-unfocused-review`):

- Build at `ac8cceb53`: `tools/unity.sh build linux64` printed `FFXU build linux64: Succeeded (0 errors)`;
  `tools/xleft.sh --host x-left sync` synced it (`Player synced to x-left ... (ac8cceb53)`).
- Sphere Grid sweep self-test, window unfocused: windowed, `--devsave=109 --selftest-sphere-grid=upgrade
  --grid-unfocused`, run `20261214-200405-2354793`, exit 0, log-scan 0 exceptions. Its lines:
  the hold taken while the window was still focused (`held by the Sphere Grid, the window focused`), then
  `ffx selftest sphere-grid: --grid-unfocused: the window lost the focus one tick after the sweep started (focused=False, auto input True)`,
  and `let go by the Sphere Grid, the window unfocused` (the self-test fails if the hold is not on while
  the window is unfocused, or is still on after the sweep);
  `--grid-unfocused: the whole sweep ran with the window unfocused: 10.86 s, 1208 Unity frames, auto input False,
  focused False`; `upgrade sweep finished stand=#322 (target=#322) litBefore=94 litAfter=97 (+3) planned=3
  locksBefore=42 locksAfter=42 notice='Sweep complete: 3 activated'`;
  `PASS (upgrade pass: nodes=828 links=834 sweepStarted=True litDelta=3)`.
- `tools/xleft.sh --host x-left sweep 7 15 27`: `3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3
  within 12/255` (7: PASS, checkpoint matched, mean 9.257; 15: PASS, matched, 6.889; 27: PASS, matched, 6.681).
- Clean-up: `tools/xleft.sh --host x-left clean --all` exit 0, then `tools/xleft.sh --host x-boss clean` exit 0.

## Follow-ups

1. The cloister skip's Confirm taps are not proven live: the implementer's run (Bevelle, devsave 71) sent 0 taps. A
   run on a cloister whose skip has a glyph to Confirm would close that. Auto Tech Copy, the logo skip and a load's
   way out of the menus were not run live by the lane or by this review; they stand on the EditMode tests.
2. The switch-off and its come-back are proven by EditMode tests only. A live plant would prove the whole path in the
   player: two UI ticks failing during an unfocused cutscene skip, then `switched off`, `allowed again`, the skip's
   `held by the cutscene skip` again and its taps going on.
3. A per-frame lease would close the class of finding 3 for good: a hold that its owner did not ask for in a UI tick
   is let go at the tick's end, so no tick condition needs checking by hand. Today the conditions were checked by
   hand. One is left as it is: auto Tech Copy syncs only on a new game update, so a hold taken just before the game
   is held (the PC menu, a parked window) stays until the game updates again, at most 24 updates later.
4. The implementer's own notes stand: click-walk's queued arrows pile up while the window is unfocused, and there is
   no per-frame lease.
5. A sweep ends as "Action stalled" after 10 s when the game is paused while unfocused (minimized with "Pause while
   minimized" on, or an F12 pause). Older than this lane.
6. The developer debug launcher's `CloisterWarp` sends Confirm without a hold and is not in the census. It is a
   developer tool; unfocused, its taps wait as before.
7. Lane B130's once-only logging is unchanged: after the session's first, a tick exception is not logged unless it is
   the one that switches the input off.
8. The subject of 7447d53ac says "a clean second"; the rule it adds is 60 clean ticks, as its log lines have said
   since ef6db082b.

Owner check: none from the review; nothing it changes is there to see when nothing fails. The lane's own check stands:
with another window focused, a Sphere Grid sweep, a cloister skip and a cutscene skip go on to their end, and F12's
input line names who holds.
