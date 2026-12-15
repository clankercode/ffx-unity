land with follow-ups
reviewed head 625df65de

# Review of B378 tick-closures (glm-5.4, medium)

Lane head as the implementer left it: 8bc39bf07. This review added three commits on `lane/tick-closures`:
79acd2824 (merge of ffxu-dev), 949af5035 (behaviour tests), 625df65de (one fix with its tests).
Logs, results XML and the census rescan are in `.scratch/tick-closures/review/` (untracked).

## Findings

1. **Fixed: a room whose map has no walk mesh asked for it again on every frame** (`ClickToMoveController.EnsureNav`).
   The lane moved the lambda out of `EnsureNav` (48 B a frame to 0 B) and its comment and report both said the read
   was still started every frame in such a room: a task and its closure a frame, and a parse of the map's data on a
   worker, in a room that gets a mesh never. Click-to-move is on by default, so that was every frame of such rooms.
   The lane's test only measured the frames before the read answered.
2. **Accepted difference: `MessageView.Separate` does not keep the old tie order.** The brief asked for the old order
   exactly, including ties. The old `Array.Sort(keys, Comparison)` is not stable: measured with the old and the new
   sort side by side (`review/separate-large.tsv`), tied 3-box inputs differ in 13 of 106 cases (the first two tie and
   the third is smaller: the old sort put the smaller one first), 2 boxes and 4 to 16 boxes are the same, and from 17
   boxes up (introsort) 297 to 300 of 300 differ. The new insertion sort gives boxes of one top their input order,
   always. That is the order the lane's comment describes and the better one (the box drawn first stays first); no
   player-visible case is known where the old tie order was wanted. The lane's own test compared against `Array.Sort`
   on 16 boxes or fewer, where the two agree, so it could not see this.
3. **Not this lane's code, found by the census rescan on the merged head: `GameHost.Update` makes a delegate every
   frame.** `GameHost.cs:382` passes `_input.IsScanTapBusy` as a method group to
   `BattleMenuView.GuardGilInput(..., Func<int, bool>? isTapBusy)`; that is a new 64 B delegate on every frame of play.
   It came in with the ffxu-dev merge (lane yojimbo-pay, ba8a50152), after the lane's census. Not fixed here: it is
   another lane's week-old code and needs a GameHost-level test this review had no harness for.

## Same behaviour, by reading old and new side by side

- `CameraModes.ReadWalls`, `BattlePortraits.ReadBack`, `ClickToMoveController.ReadNav`: the lambda body is a method
  with the captured values as parameters; same result, same early returns.
- `AutosaveKeeper.CopyOnWorker`: the old lambda read `classic` when the task ran; the new method takes it as a
  parameter, so it is the same value and no longer read after `Tick` returned.
- `SaveController.Tick`: the new nested `SaveWrite` class copies every captured local when it is made; `Tick` changes
  none of them afterwards. No field of `SaveController` holds state between calls that was per-call before.
- `LoadingModel.PickHeld` / `Best`, `LoadingView.WantSpare`: same pick and order.
- `CtbBar.Get` / `Make`: the same four ways (held row; held row that was leaving; free row; new row), the same fields
  set in the same order, `_entries.Add` moved into `Make` where the row is made (once per row, as before). The
  callbacks close over the row they were made for and `this`, nothing cached in a field.
- `MessageView.Separate`: same second loop; only the sort differs (finding 2). 0 and 1 boxes: both loops do nothing.

## Tests

- **The lane's allocation tests fail on ffxu-dev's runtime** (`review/old.xml`, ffxu-dev's nine runtime files checked
  out over the lane's, ffxu-dev's `LoadingScreenTests` too because it names `PickHeld`): all 11 fail
  (`AutosaveKeeperTickTests` 2, `SaveControllerTickTests`, `CameraModesEnsureWalkTests` 2,
  `ClickToMoveEnsureNavTests` 2, `BattlePortraitsProbeTests`, `LoadingViewWantSpareTests`, `CtbBarGetTests`,
  `MessageViewSeparateTests`); 295 tests: 274 passed, 18 failed, 3 skipped. The other 7 failures were this review's
  own tests at the time (their helpers' faults and finding 2).
- **No flake:** the lane's 11 tests passed in each of the 10 runs whose results were kept (`red`, `g1` to `g5`,
  `h1` to `h3`).
- **Final tree, three times** (`h1`, `h2`, `h3`): 302 tests, 299 passed, 0 failed, 3 skipped, each time.
- **New `PerFrameClosureBehaviourTests.cs`** (949af5035): `MessageViewSeparateOrderTests` (3: two boxes of one top;
  2 to 40 of them with other tops before, among and after; boxes by top in any input order),
  `CtbBarMakeTests` (3: hover and click as before; the leave of a row that is not hovered; a row that left is given
  again with its callbacks), `SaveWriteTests` (6: the old lambda kept word for word beside `SaveWrite` on the same
  six save paths), `ShowcasePickHeldTests` (random against `Pick(held.Contains)`).
  Not covered: whether the row's click callback stops the click (`StopPropagation`); a row on no panel has no way
  over the tree to see that in EditMode.
- **The fix's tests** (`ClickToMoveNavReadTests`, 625df65de): a frame after the read gave no mesh allocates nothing,
  with the read answered and with it still running; the room is asked again a second later and a new room at once.
  Red on the lane's head (`review/red.xml`: 3 failed), green after (`g1`, `g2`, `h1` to `h3`).

## The census

Spot-checked against the source, seven rows the census marks "no closure" or "not steady": all as stated.
`FoliageRuntime.BeginSyncFallbackForMissingStrips` (closure once per room setup, on a readback that timed out or
failed), `CutsceneSkip.Tick` (a method-group delegate only on the tutorial-stall path), `Ui.TickOwnedSave` (method
groups only while the game's save screen is open), `Ui.TickPickups` (`_pickupName ??=` once), `LoadingScreen.Tick`
(`_weaponOf ??=` once per 30 frames), `OpeningPyreflies.Tick` (its delegate remade only when the draw object
changes), `RoomColliders.Tick` (closure inside `if (_baking == null)`).

Rescan of the merged head with the lane's `ilscan` on the built assemblies (`review/census/now-*.tsv` against
`census/after-*.tsv`): 954 frame-named methods (the lane's 948 plus 6 from ffxu-dev, all with no closure); closures
made on a method's entry line: 23 of 23, the same ones; closures deeper inside: 6 of 6; delegates: 26, one more than
the lane counted, `GameHost.Update` (finding 3). Every name on the entry-line list is a self-test, a census or
debug tool, `ModHost.MotionFrameIndex`, `CameraModes.ReadWalls` (its closure is made only when walls are read),
`FoliageRuntime.BeginSyncFallbackForMissingStrips` or a constructor.

**Does a production per-frame method still allocate on its idle path?** One closure, nowhere: the lane fixed the
eight it found. One delegate, yes: `GameHost.Update` (finding 3, 64 B a frame). Outside closures, in methods the lane
touched: `AutosaveKeeper.Tick` makes two `FileInfo` a second, `MessageView.Separate` makes its two arrays (96 B),
`CutsceneSkip.Tick` a delegate per call on its tutorial-stall way.

## Checks

- `tools/unity.sh check`: EXIT 0, "FFXU compile ok" (`review/check2.log`, on 625df65de).
- The brief's filter, three times: 302 tests, 299 passed, 0 failed, 3 skipped, each time.
  `PerFrameClosure|AutosaveKeeper|LoadingScreen|Save|CtbBar|MessageView|ClickToMove|CameraModes|BattlePortraits|Ctb`
- `tools/unity.sh build linux64`: Succeeded, 0 errors (`review/build.log`).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/tick-closures-review tools/xleft.sh --host x-left sweep 7 15 27`:
  3/3 PASS, 3 exact map/update matches, 3/3 within 12/255, median / worst mean RGB difference 6.895 / 9.184
  (`review/sweep.log`, results in `.scratch/sweep/`).

## What the fix changes for the player

A room whose map has no walk mesh, or whose read failed, is asked again a second later instead of next frame. Before,
a failed read was retried every frame; now a click in the second after a failed read finds no mesh and does nothing,
once. Sweep exact, so the three developer saves notice nothing.

## Follow-ups

1. `GameHost.Update` (`GameHost.cs:382`): keep one delegate for `_input.IsScanTapBusy` instead of a new one a frame
   (finding 3). A one-line fix in yojimbo-pay's code; worth its own small lane with a test on the line.
2. `AutosaveKeeper.Tick`: two `FileInfo` a second on its steady path.
3. `CutsceneSkip.Tick`: a delegate per call on the tutorial-stall path.
4. `MessageView.Separate`: two arrays a frame (96 B) while boxes overlap; a pooled pair would take it to 0.
5. The census lives only in `.scratch` (`census/`), so the next lane cannot rerun the comparison from the tree; the
   `ilscan` tool and `census.py` are worth a place under `tools/`.
6. A behaviour test of `CtbBar`'s click stopping at the row needs a row on a panel (a `PanelSettings` in EditMode).
