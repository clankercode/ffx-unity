land with follow-ups

# B497 free-cam-keys: review (glm-5.4, medium, 2026-12-17)

Reviewed `lane/free-cam-keys` at 198d658d4 (lane code 81670e4c4) against the owner's rule (2026-12-17): F toggles
the free camera; in the field F on holds the game, in a battle it never does; P pauses and resumes while Free is
drawn; F off lets go of Free's own hold only; other owners' holds are never touched.

**Verdict.** No pause leak and no input leak on any path I could trace. Two small defects, each fixed in its own
commit behind a test that failed first. The follow-ups are decisions and polish, not blockers.

Line numbers are those of the merged tree (d905c7b98, ffxu-dev 6547d9b57 merged). Paths under
`unity/FFXUnity/Assets/FFXU/`.

## Merge

`git merge ffxu-dev` twice. At the start: already up to date (ffxu-dev was 89c131c26, the branch's own merge base,
merged by 81670e4c4), so there was no merge commit to make. After the fixes ffxu-dev had moved 108 commits; the
second merge is d905c7b98, clean (no conflicts). Of the files this review touches, only GameHost.cs also changed on
ffxu-dev (2 lines elsewhere in the file). The checks below were run again on the merged tree.

## What I checked

**Pause leaks.** Every path that ends Free goes through `CameraModes.Leave` (Runtime/Cameras/CameraModes.cs:764),
which asks the release only if `FreeCamPause.Holding`, sets it false, and releases `GameInput.HoldAll`:

- F off, the Mode row of the operations menu, a mode pick: all go through `Ask` (:241), and the next Update leaves
  Free (:365).
- A battle's end, a game over, leaving a battle, the option switched off while the camera is free: `BattleFreeStep`
  (:429) gives (false, false), the drawn mode returns to Game, `Leave` runs (:489).
- Field Free, then a battle the game ran into: Free is still drawn and the hold is as it was (held, until P); F
  leaves it. The battle's free camera, then the field: dropped on `!inBattle`, then `Leave`.
- A room change under field Free: Free is always effective, so the hold stays exactly while Free is drawn.
- The host stopping, or no view: the early return (:317) calls `Leave`; so does `OnDestroy` (:276).
- The game already held by another owner (the Esc menu, a minimized window): the owners are apart in `PauseHolds`,
  and Free's release removes only its own (test AnotherOwnersHoldOutlivesFOff).
- Focus loss only unlocks the cursor (:284): Free is still drawn, so its hold stays.

**`HoldPause` refusals.** Handled two ways by the lane; one finding, fixed (F1 below).

**Input.** F and P are read only through `HasInput` (:511: `FfxuKeys.HotkeysFree`, the operations menu closed, the PC
menu not blocking, name entry closed, the room map off) and `PressedFree`. F is withheld from the game.
`GameInput.HoldAll` has four writers, all in CameraModes (:502, :737, :748, :771), and each state that sets it has
its `Leave`.

**Cost with the option off.** `Update` reads `s.World.Battle` and F's `wasPressedThisFrame` (:332-338);
`StepBattleFree` is not called, and the old early return still fires for Asked Game and Drawn Game (:339).
`FreeCamToast.Tick` (Runtime/UI/FreeCamToast.cs:58) compares two ints and returns; its lines are rebuilt only when
`FfxuKeys.Version` changes. The caller (Runtime/UI/Ui.cs:570) allocates nothing on the way.

**RealDataIsolation.** `CameraModes.ResetForTest` (:268) resets `Asked`, `_beforeFree` and `ForcedBattleFree` (whose
setter also clears the read flag): every static the lane added. Tests/EditMode/RealDataIsolation.cs:212 calls it.

## Findings and fixes

**F1 (low; fixed in 0cc5444f9): a refused hold was claimed.** `GameHost.HoldPause` (Runtime/GameHost.cs:640)
returns whether the set of owners changed, not whether the game is held, and sets `refused` when the game would not
change its native pause (it is not running; native game.rs `set_paused` fails only then). `FreeCamPause.Enter` took
that return value as "held" and `Toggle` set `Holding` unconditionally; neither looked at `refused`, and nothing took
the owner back out. After a refused ask Free showed the paused toast of a running game, the operations menu's Load
refused as if the game were held (Runtime/Operations/BuiltInRows.cs:94), and the owner stayed in
`GameHost.PauseHolds` until Free was left. Nothing stuck (the next update without a game leaves Free), but it was
not one rule, and the toast lied.

Fix: Enter, the pause key and leaving go through one `FreeCamPause.Hold` (Runtime/Cameras/FreeCamPause.cs:64): a
hold is claimed only when the game took it, and a refused hold is taken back at once. The owner is now a named
`PauseHolds.Owner` ("the free camera"), so F12's "still held by ..." and a bug report's input-state line name it
instead of "another view". The pause key's log line says when the game refused. The hold's non-refused behaviour is
unchanged (the 5 lane tests on it still pass).
Test: ARefusedHoldIsTakenBackAndNotClaimed (Tests/EditMode/FreeCameraKeysTests.cs:160), red in 10b68f84a.

**F2 (low; fixed in ffe099b9b): the battle bar lit Auto while the camera was the player's.** Render set `cam-on`
from `pick < 0`, which also holds under the battle's free camera, so "Camera · free" hung over a lit Auto.
`BattleCameraBar.AutoOn` is now `pick < 0 && !free` (Runtime/UI/Battle/BattleCameraBar.cs:236, used at :292).
Test: TheBarsAutoIsNotLitWhileTheCameraIsFree (FreeCameraKeysTests.cs:370), red in 10b68f84a.

Commits after the lane's report:

- 10b68f84a test: the two tests, red, and the seams they need (`IFreeCamPauseHost.HoldPause` carries
  `out bool refused`; `BattleCameraBar.AutoOn` is a named rule). No behaviour change.
- 0cc5444f9 fix: F1.
- ffe099b9b fix: F2.

## Checks

- `tools/unity.sh check`: `FFXU compile ok` (on ffe099b9b, and again on the merged tree d905c7b98).
- `python3 -I tools/check-test-filter.py "<filter>"`: ok; it selects both test classes with lines added on the
  branch (FfxuKeysTests +2 lines, FreeCameraKeysTests new).
- `tools/unity.sh test EditMode "<filter>"` on 10b68f84a (the red step): 149 total, 147 passed, the 2 new failed for
  their own reasons (the refused hold: expected [true, false], got [true]; Auto: expected False, got True).
- The same on ffe099b9b: 149 passed, 0 failed, 0 inconclusive, 0 skipped.
- The same on the merged tree d905c7b98: 149 passed, 0 failed, 0 inconclusive, 0 skipped.
- Logs: `.scratch/free-cam-keys/review-red.log`, `review-green.log`, `review-merged.log`.

Not run by me: the full EditMode suite (the lane ran it once at 81670e4c4: 5801 passed, 0 failed, 3 inconclusive
from a foreign live player, 41 skipped), native, and any player run. The fixes are behind unit tests and touch no
path a live run would exercise differently, so none was needed. The full suite and native were not run on the merged
tree either: that is the lead's post-land check.

## Follow-ups

1. **Free entered in a battle by another way still holds the battle.** The owner's "in battle, keep it unpaused" is
   applied to F only: `EnterHolds(_battleFree)` (CameraModes.cs:395, :730) tests the feature, not the battle. The
   operations menu's Mode row stepped to Free in a battle, `--camera=free` and a self-test's `Ask(Free)` hold the
   battle as before the lane, and Runtime/SelfTests/RagdollSelfTest.cs:593 relies on that for its afloat stage. If
   the rule should hold for every way in, those self-tests need another way to hold. Related edge: with the battle's
   free camera on, stepping the Mode row to Free makes the next F do nothing visible (it toggles `Asked` back to
   Game); the press after it toggles the controls.
2. **The take-back of a refused hold lives in each holder.** Census of the 9 holders in Runtime that go through
   `GameHost.HoldPause`: 6 take a refused hold back (BackgroundPower.cs:454, Debug/AtelView/AtelView.cs:251,
   Debug/StateOverlay.cs:258, StateView3D.cs:557, Map/MapView.cs:1188, and FreeCamPause now); 3 do not
   (Debug/BugReports.cs:456 stores the "changed" answer in `_held` but releases on close; BuiltInRows.cs:61-62 sets
   `_paused = on` behind an IsRunning guard; UI/PcMenuCore.cs:10 keeps no state from it). None leaves a stale owner
   today. A `GameHost.HoldPause` that takes a refused hold back itself, plus a source-scan rule test, would make it
   one rule for every holder; that touches the shared host, so it is not in this review.
3. **P with the battle's free camera controls off reaches the game too** (input is not held then). Harmless with the
   game's default key map; a player who binds P in the game's own config gets both. The lane's report already notes
   that this case is covered by the code path only, not by a live step.
4. **Two settings strings hard-code F:** Runtime/UI/OptionsPanel.cs:518 (the Battle free camera row's description)
   and :1042 (the Controls note). Right with the default binding, stale after a rebind; the toasts and the help line
   use the bound key.
5. **Two summaries are stale:** CameraModes.cs:22-25 ("Free: the game held at its frame boundary") and
   Runtime/Cameras/CameraMath.cs:58 ("Free always (the game is held anyway)"). In a battle Free is not held, and in
   the field P lets the game run.
6. **Field Free with P letting the game run through a room change.** Free stays drawn (`CameraMath.Effective`, :73),
   and the player's input is held from the game, so a scripted room change leaves the camera where it was, outside
   the new room, until F. No leak; the owner may want Free to return to the game's camera there.
7. From the lane's report, unchanged: the battle free camera needs "Battle camera controls" on; no Classic-look
   pictures of the toasts or of the bar's "free".
