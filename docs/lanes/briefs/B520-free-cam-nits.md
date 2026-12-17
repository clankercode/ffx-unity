# B520 free-cam-nits: B497 free-camera review follow-ups (code only)

Source: B497 free-cam-keys review (main tree `.scratch/landed/free-cam-keys/REVIEW.md` once closed out; until then
`/data/projects/ffx-unity-wt/free-cam-keys/.scratch/free-cam-keys/REVIEW.md`, "Follow-ups" 2, 3, 4, 5, 7). Items 1 and 6
are owner decisions and are not this lane.

## Do (test-first, one commit per item)

1. **A refused hold is taken back in one place.** Today 6 of the 9 `GameHost.HoldPause` holders take a refused hold
   back themselves (BackgroundPower, AtelView, StateOverlay, StateView3D, MapView, FreeCamPause). Make
   `GameHost.HoldPause` (or one helper beside it) do it, remove the copies, and add a source-scan rule test that fails
   if a holder hand-rolls it again. `GameHost` is shared: run the full EditMode suite once.
2. **P is withheld from the game while Free is drawn**, in battle and field, so the pause key never reaches both. The
   conflict check: a game action bound to the pause key warns (`FfxuKeys.cs` `Conflict`/`GameConflict`, ~l.203/239).
3. **Settings strings use the bound key**, not a hard-coded "F" (`OptionsPanel.cs` ~l.518 and ~l.1042), the way the
   toasts and help line already do.
4. **Stale summaries:** `CameraModes.cs:22-25` and `CameraMath.cs:58` describe the old "Free always held" rule. Fix the
   words to what the code does now.
5. **An EditMode test of the wiring:** a seam (like `IFreeCamPauseHost`) for `StepBattleFree` and `Leave` so a test
   drives F, the battle's end and a game over and checks `GameInput.HoldAll` and the hold together.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "FreeCam|CameraModes|CameraMath|FfxuKeys|OptionsPanel|GameHost|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`
  (check-test-filter first), plus the full EditMode suite once (shared `GameHost`).
- One live x-boss hidden run of the existing free-camera self-tests on your player; developer saves only.
