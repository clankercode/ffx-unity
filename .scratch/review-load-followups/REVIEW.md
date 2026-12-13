land
reviewed head 6bfd16f38 (landed as a065dc3c8); fixes on lane/review-load-followups at 11fb2ddc6 (merged with ffxu-dev at f38efe93a)

# Review of B287 load-followups (after the fact, Opus medium)

## Findings

1. **A capped reveal wait could still pass (fixed, 11fb2ddc6).** `RevealSettleWait` returns true when its 6 s cap runs
   out, and all three callers in `ResultsLoadFlashTest` treated that the same as "the reveal finished". The run then read
   the frame and could log PASS: the initial field, the battle field return (that path never looked at `TimedOut`), and
   room mode, where a capped wait only added " (cap)" to the PASS line. The brief asks for a clear failure line. Now
   `RevealSettleWait.CapFailure(where)` gives a FAIL line ("<where>: foliage reveal or loading screen still holding
   after the 6.0 s cap"), and every caller ends the run with it. Test: `CappedWaitIsAFailureLineNotAPass`.

2. **The done signal is the real end of the reveal (no change).** `FoliageRuntime.Ready` and the reveal hold's release
   happen in the same `LateUpdate`. The test reads them after `WaitForEndOfFrame`, and in room mode it also waits for
   the loading screen to go (`!screen.Shown`), so it can't end a frame early. Live: hold released after 936 ms,
   `revealWait=1168ms`. The same holds for the lane's runs: 1006 → 1240 ms and 1031 → 1248 ms.
   - **Can it never fire?** No flora, Classic, Foliage Off or a non-`/map/` room all give `Ready = true` and no hold,
     so the wait ends on its first frame and adds only the settle window. If there's no `FoliageRuntime` at all,
     `FoliageState()` reports ready.
   - **Visibility wait.** `FloraVisibilityGate`'s wait-for-visible-parts sets `Ready = false` for a bounded time
     (`WaitVisibleTimeoutSeconds`), which is still under the 6 s cap.
   - **A stuck reveal.** A broken reveal is itself capped at 2 s by `FoliageRevealHold`, so the 6 s cap only catches a
     loading screen that never clears. That is a real failure, and after fix 1 it is reported as one.

3. **GameStopped clear: correct, no leak (no change).**
   - **Polled, not subscribed.** `GameHost.GameStopped` is a property that `LoadingScreen.Tick` polls every
     `LateUpdate`. Nothing subscribes, so there is nothing to unsubscribe on destroy or on a second start.
   - **Every hold is released.** `Clear` drops `LoadCover` (`Fail`), `GameAudio.LoadDucked`, `LoadingWaitRule` (the
     B106 return grace and the pre-battle room) and the view (the showcase is cancelled and released). It also lets go
     of the host input capture.
   - **B95 and B279 holds aren't the screen's to release.** B95's `RoomLoadHold` belongs to `StateView3D` and B279's
     pause-free reveal hold to `FoliageRuntime` (`ClearRevealHold` on disable/destroy). After a stop, the host stops
     stepping the game (`GameHost.Update` returns early on `GameStopped`), so a pause hold left behind has no effect.
     B279 added no `AudioPause` hold.
   - **Exactly once.** `Clear` runs every frame while stopped, but it is idempotent: `LoadCover.Fail` is guarded by
     `Active`, `SetLoadDucked` logs only on a change, `LoadingView.Clear` returns early when idle, and `Capture(false)`
     happens only while `Shown`. So you see one `-LoadDucked` line and no repeats.
   - **A stale screen can't come back.** `GameStopped` is never reset in-process. "Return to title" and "Load" from the
     stopped screen relaunch the process (`Ui.RelaunchToTitle` / `RelaunchWithSave`), so nothing can make a stale
     screen reappear or clear a new one. A `LoadingView` instance that finishes after `Clear` is dropped by
     `Release()`'s continuation.
   - **Title → Load without a stop.** This path doesn't go through `GameStopped`. It is B148's existing `LoadCover`
     flow, which this change doesn't touch.

4. **Nits (no change).** `OnDestroy` now calls `Clear`, which also fails an active global `LoadCover.Rule` when the
   screen object is destroyed mid-load. In the player that happens only at quit. The `DestroyImmediate` branch exists
   only for EditMode tests.

## Mutation (tests fail without their change)

I removed the `GameStopped`/`IsRunning` guard from `LoadingScreen.Tick` and made `CapFailure` always return null, then
ran `LoadingScreen|ResultsLoadFlash`: 45 tests, 42 passed, 3 failed.
- `GameStoppedClearsShownScreenAndAllHolds`, `GameStoppedClearsPlainRoomChangeScreenWithoutLoadCover` (expected
  `False`, was `True`).
- `CappedWaitIsAFailureLineNotAPass` (null).
- `StoppedHostClearsShownScreenAndCaptureHold` still passes: it covers `!Started`, which was already guarded before
  B287. The lane's "3/3 fail" was for a bigger revert.

Afterwards I restored the code.

## Checks

- `tools/unity.sh check`: FFXU compile ok.
- `tools/unity.sh test EditMode "LoadingScreen|ResultsLoadFlash|LoadAudio|Foliage"`: 114/114 at 11fb2ddc6. Run again
  after the `ffxu-dev` merge (B295 touched `FoliageRuntime`, but not `Ready` or `RevealHolding`): 114/114 again at f38efe93a, compile ok.
- Live on x-boss, player built from 11fb2ddc6: `--devsave=7 --selftest-results-load-flash --rlf-mode=room
  --rlf-room-devsave=33 --rlf-music-gaps` → PASS (bsil00 → mihn00: wait=1423ms, revealWait=1168ms,
  shownFrames=211, maxAlpha=1.000, pauses=0, underruns=0), log-scan ok. Log: `rlf-room-live.log`.
- Both boxes cleaned (x-left had nothing; x-boss 326 MB removed).

## Follow-ups

- None needed to land. Optional: a live run of a planted stuck screen (for example `--rlf-mode=room` with a forced
  `screen.Shown`) to see the new FAIL line in a player. The EditMode test already pins the logic.
