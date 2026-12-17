land with follow-ups
reviewed head 414d7c81d

# B520 free-cam-nits: review

Lane head reviewed: f40c85e30 (report 6e53e10ed). ffxu-dev had moved, so it was merged first (afb3faf71,
clean; four commits on the other side, two of them in CameraModes.cs). Four review fixes on top, each its
own commit. Nothing the player sees changes, apart from where one Controls note is refreshed.

## Findings

1. Item 2's caveat was wrong, and it hid the one real hole (reported, not fixed: wider than this lane).
   REPORT.md says FFXU reads P in the same frame Poll ran, so the game is blocked "only from the next
   frame". Not so. The cameras ask after every Poll while Free is drawn (CameraModes.Update), and the
   next Poll takes the ask up before its key loop. So P pressed on any frame after Free is first drawn
   never reaches the game, not even on its own press frame, and a held P stays kept until let go. Two
   new tests drive the real GameInput.Poll: with the ask, 0 presses reach the game (press frame, held,
   let go, pressed again); without it, 1, 1, 1, 2.
   The lead's question, answered: a single P press cannot open the pause menu at all. FFXU's PC menu
   opens on Esc, the pad's Select or the Settings key (PauseView.ReadOpenInput), never P; the Settings
   key cannot be re-bound onto P from the Controls page (its scope overlaps the pause key's). A game
   action on P: none by default (P is in none of the game's default actions), and the Controls page now
   refuses to bind one to P. So P reaches the game in one case only: pressed in the very frame Free is
   FIRST drawn (F and P within one frame, about 16 ms at 60 fps), because that frame's Poll ran before
   Free was drawn, and only with a game action bound to P by a settings file saved before this lane or
   edited by hand. Then it fires once, for one frame. Closing that needs the camera's decision made
   before Poll (GameHost.Update's order), so it is a follow-up. CameraModes.WithholdsPauseKey now says
   which frame has no ask.
2. Item 5's seam tested a copy of the code it was for. StepBattleFreeForTest and LeaveForTest
   re-implemented Update's transition: they set the hold and GameInput.HoldAll but never Drawn, never
   made item 2's ask, and the battle's drop (its end, a game over) did not block the held input as the
   real Leave does. Update's own wiring could have been broken with both tests green.
3. Item 1's take-back had no test of its own. PauseHoldTakeBackGuardTests checks the rule by a source
   scan and re-plays the take-back on a PauseHolds. The line in GameHost.HoldPause was untested
   (GameHost.cs is outside the scan by design), so deleting it left everything green.
4. Item 4's new summary was wrong about the input. The CameraModes summary said that in a battle
   "nothing is held on entry: the game and the input go on". That is true of the game only: with the
   camera's controls on, the player's input is the camera's (HoldAll), and the key again gives the
   battle its menus back. CameraMath's summary was accurate but wrapped mid-sentence. The guard bans
   three old phrases, so it would have caught neither (left as it is: it guards the old rule).
5. Item 3, small: the Controls note was rebuilt at the last row of every Refresh, whatever page was
   refreshed, found by comparing each row with the last one. It is now rebuilt once, after the row
   loop, for the Controls page only.
6. Doc: HoldPause returns true also for a hold the game refused and the host took back at once. Its
   summary says so. The one caller that reads the value (the bug report) only uses it to let go on
   close, which is harmless.

Checked and found right (no change):
- Holds and take-backs. F off, a battle's end, a game over, leaving the battle, the option switched off
  and the game stopping (Update's no-game path, OnDestroy) all end in Leave(Game), which lets go of
  Free's own hold, HoldAll and the held input together. A room change cannot run under the field's Free
  (the game is held). A load is refused by the operations menu while Free holds (B497's design); a load
  from a battle's free camera with its controls off leaves the battle, and BattleFreeStep drops the
  camera when the battle is gone. The PC menu's hold is its own owner on the shared flag: opening or
  closing the menu neither frees nor traps Free's. A refused hold claims nothing (Holding = on &&
  !refused), the host drops it in the same call, and Leave asks nothing for it.
- Key strings. The free camera's toasts rebuild when FfxuKeys.Version changes; the operations menu's
  help line, the Settings row's description and the Controls note read FfxuKeys.KeyOf. Free camera and
  Pause game have no pad button, so there is no pad string to follow. The hard-coded F and P left are
  self-test log lines.
- Allocations and Update. The new per-frame code is one comparison at the end of CameraModes.Update
  (after the game-only early return, so nothing runs while Free is off) and one static bool test at the
  top of GameInput.Poll. AllocationWindowsRuleTests pass.

## Fixes

- 68750d0c4 lane(free-cam-nits): wiring seams use Update's transition; Poll proof
  CameraModes.Draw is the one transition: Update's last step, and what both seams end in. The wiring
  tests assert Drawn, the hold, HoldAll and the held-input block together, and the game over drop counts
  its block (Blocks 1 to 2), as Update always did. Two tests drive the real Poll (finding 1). The seams
  leave no pause-key ask standing for the next test.
- bcc30cfc8 lane(free-cam-nits): summaries say what Free does in a battle (finding 4)
- 18ceb321f lane(free-cam-nits): Controls note refreshed once, on its page (finding 5)
- 414d7c81d lane(free-cam-nits): the host's take-back tested through the host (findings 3 and 6)

## Checks (on 414d7c81d)

- tools/unity.sh check: ok (FFXU compile ok, after a 1560 s wait for a build slot)
- python3 -I tools/check-test-filter.py on the brief's filter plus the lane's three guard classes
  (PauseHoldTakeBackGuard, CameraSummaryGuard, OptionsPanelDescriptions): ok; it selects all five test classes the
  branch changed
- Filtered EditMode, that filter: 97 tests: 96 passed, 0 failed, 1 inconclusive (unity-EditMode.ADiw4E1Q.xml). The
  inconclusive one is UiOrderTests' real-data check: the owner's own live player saved its settings.json during the
  run, so the check could not tell that change from a test's. It passed in the lane's run and in the full run below
  (all 10 UiOrderTests and the 11 RealDataIsolation tests passed there).
- One red re-taken by mutation (the report lists the reds): the take-back line out of GameHost.HoldPause and a
  hand-rolled copy back in FreeCamPause.Hold, then PauseHoldTakeBackGuard|FreeCam: 37 tests, 3 failed, 34 passed
  (unity-EditMode.GyBo91y4.xml). Red, as they should be: TheHostDropsARefusedHoldInTheSameCall ("the refused owner is
  not left counted"), NoHolderTakesARefusedHoldBackItself (the scan names the copy) and
  ARefusedHoldIsTakenBackAndNotClaimed (the copy asks twice). Both files restored after; tree clean.
- Player: tools/unity.sh build linux64: Succeeded (0 errors), from 414d7c81d.
- Live, one hidden run on x-boss, --selftest-battle-free-camera, devsave 7: PASS. "ffx selftest: PASS
  (selftest-battle-free-camera: F on/off, W moved, the camera stayed, the menu opened and closed, Auto went back)";
  exit 0; log-scan ok. The one error-looking line in its log is FMOD's "Fail to create SFX project ... 0001.fev",
  which is in every player run's log (89 of 89 of the main tree's run logs looked at), not this lane's. The run's log
  is kept in .scratch/xleft/.
- Slot waits, measured: the compile check waited 1560 s for a build slot (three held by other lanes), the build 30 s,
  the test runs 0 s.
- Full EditMode suite, on 414d7c81d: 6071 tests, 6026 passed, 0 failed, 0 inconclusive, 45 skipped
  (unity-EditMode.PAG9ZBuQ.xml, 200 s). Not planned: the re-run of the one inconclusive test above was asked as a
  filtered run (UiOrderTests|RealDataIsolation) and Unity ran the whole suite instead (its command line in the log
  carries the filter). Against the lane's run on f40c85e30 (6031: 5987 passed, 1 inconclusive, 43 skipped): 40 tests
  more and none gone. 3 are the review's; the other 37 came in with the merged ffxu-dev commits
  (DecalFlickerVerdictTests 12, ClothSideTests 6, WalkModelTests 6, WalkModelHairTests 5, WallRunMeterTests 5,
  WalkModelFloorShaderTests 2, Rooms3DTests 1); 2 more skipped, both in WalkModelHairTests.
- Process: one watch command I wrote used pgrep -f by mistake. It matched nothing and signalled nothing, and was
  replaced at once by a watch on the log file.

## Implementer quality (muse-ember lane)

Well:
- One test-first commit per item, each red named with its log and XML; small diffs in each file's own
  style; nothing touched that the brief did not ask for.
- The take-back moved into GameHost.HoldPause, and its source-scan guard reads the whole of Runtime:
  it found two hand-rolled copies the brief had not named (FoliageRuntime, ModRuntime).
- The conflict side of item 2 was thought through (GameConflict, and Reset moving game actions off P).
- The full suite and two live self-tests were run, and the report has an honest-limits section.

Badly:
- It reasoned about item 2's press frame instead of testing it, and got it wrong both ways: it
  reported a hole that is not there from the second frame on, and missed the one-frame hole at entry.
- Item 2's wiring had no test at all: its only test checks a pure predicate (WithholdsPauseKey), so
  the item's red was a compile error, not a failing assertion.
- Item 5's seam re-implemented the code it was meant to prove (finding 2).
- Item 1's behaviour had no test (finding 3); a guard by source scan stood in for one.
- Item 4's replacement summary was inaccurate about the input in a battle, and its guard could not
  have noticed (finding 4).

The code is sound and conventional. The weak spot is tests that sit beside the code instead of on it:
three of the five items could have been broken with their tests green.

## Follow-ups

1. Free's first frame (finding 1): decide the camera mode before GameHost polls, or let GameHost ask
   CameraModes whether Free will be drawn this frame, so the pause key is kept from that frame too.
   Small and optional: it needs F and P in one frame, and a game action on P that the Controls page no
   longer allows.
2. The same hole from the other side: a settings file saved before this lane may still bind a Gameplay
   action to P. Moving such a binding off P when the settings load (FfxuKeys.Reset's rule, once) makes
   the hole above unreachable.
3. CameraSummaryGuardTests bans three phrases. If the summaries are reworded again, a test that reads
   the rule from the code (EnterHolds, HoldsInput) would guard more than words do.

## Owner check

Field: press F. The game pauses and the camera is yours (WASD, mouse, Q/E). Press P: the game runs on
with the camera still yours, and the toast says so. P again: it holds. F: back to the game's camera,
which goes on. Nothing pressed in Free should reach the game, P included.

Battle (Settings > Game > Battle camera controls on, Battle free camera on): press F. The camera is
yours while the battle waits for a command. F again gives the menus back and the camera stays; the bar
is the way back to the battle's cameras. P holds the battle, P again runs it. Win or lose: the free
camera is gone and nothing stays held (F12's input line names no "the free camera" among the holders).

Settings > Controls: rebind Free camera to G. The toast, the operations menu's help line and the Battle
free camera row's description now say G. Then try to bind a Gameplay action to P: it should be refused
("P: held by FFXU: Pause game (free camera)").
