land with follow-ups
reviewed head 145f0ff97 (lane B588 showcase-clips); review fixes on lane/review-showcase-clips up to 4a5400250

## Verdict

The capture tooling is gated as asked: nothing it adds runs in a player's normal launch. The stick fix is the class fix
and is safe for players. One small fix was made (WarpWait's running count after a load). The follow-ups below are minor
and do not block landing.

## Checks against the prompt

1. **Never on in a normal launch.** `ShowcaseClip.Install` adds the component only when `WantedFor(args, BuildFlavor.IsDev)`:
   a dev build *and* a non-empty `--selftest-showcase=`. A player launch, `--mods`, a release check and any other
   self-test never create it. So nothing ever sets `GameAudio.PulledByClip`, `GameStateView.ClipAlpha`,
   `Time.captureDeltaTime`, `HoldPause(this)` or `GameInput.HoldAll = false`: every writer of these is in
   ShowcaseClip.cs (grep). `ShowcaseClip.OnDestroy` resets all of them on quit or teardown (ClipAlpha null,
   captureDeltaTime 0, PulledByClip false, its HoldPause released, the stick zeroed, the input device removed,
   backgroundBehavior restored). The stick and the hold are also cleared on the normal path after the frames.
   FallingWaterRuntime's new `ClipAlpha == null` term is true in every normal run, so its `held` is unchanged.
2. **Stick fix (b9c995e61).** Before B524 (af03b859a, 12-18) the idle driver zeroed any non-zero stick on every
   LateUpdate (order 145). Every other writer that ran before GameHost's poll on the next frame was wiped, so every
   stick-driven self-test travelled 0 units. Now the driver gives back only a stick it set (`_steered`). Every exit path
   still releases its own stick: Idle (no runtime or host, no loop owner, a room change), PauseSteering (battle, no
   control, Esc/menu hardStop, F4 stop through LoopOwner → Idle), EndRun, stuck/replan, ring advance, a click-to-move
   takeover, and OnDestroy (mod reload and driver teardown). Click-to-move owns its stick and zeroes it in StopWalk on
   every cancel (room change, control lost, real input, disabled, free camera) and on destroy, so it never relied on the
   driver's zeroing. Real keys and pads take precedence over the synthetic stick in GameInput.PadPoll (`!realBtn &&
   !realStick`), and `GameHost.ReleaseHeld` still zeroes it on focus loss and capture. Self-test writers zero the stick
   in their own `finally` or after their legs, and they run only under their own flags. No path found where a test or
   showcase stick leaks into normal play.
   The test `IdleDriverLateUpdateKeepsAWalkersStickButReleasesItsOwn` calls the real LateUpdate/OnDestroy. Its first
   assert ("an idle driver leaves a walker's stick alone") fails on the old Idle body, so it is a real regression
   guard. AutoRunUntilSelfTest gained `stickFree` checks after F4 and after the item stop.
3. **WarpWait.** `UntilGameRunning` is capped by wall clock (20 s default), and `onCap` is required. Every caller acts
   on the cap on the next line: UnderwaterCensus (`Finish(false)`), RoomShadowSelfTest (`_failures.Add` + yield break),
   FarplaneProbe (`Quit(1)`). The source scan in `ACappedWaitForTheGameToRunReportsItAndEveryWalkerStops` checks this
   for any new caller: the line after must test `held`/`capped` and fail. A caller that only logs and walks on fails
   the scan. It is a line-shape rule (a caller using another variable name fails too, which is the safe direction).
   WalkModel's FieldReady and AnimReaders' WaitField only add `HoldsClear` to waits that were already bounded (WalkModel
   `Until(..., 120/15)` and the 60 s exit loop; AnimReaders' run-wide `selftest-timeout`). The showcase walk's own wait
   is `WaitFor(..., 30)`.
   **Found and fixed:** `GameRunning` anchored `_from` at the first clear update and never moved it back. After a load
   the game's update count restarts low (MapLayers.cs and TickMeter.cs both handle this), so `update - _from` stayed
   negative and the wait sat out its whole cap, then failed a walker that would have run. See the fixes below.
4. **Audio route A.** On the normal path, after the frames the clip pulls the trailing lead, sets `PulledByClip` false,
   and only then copies the samples. Every early `Finish` that fires after `PulledByClip = true` (the park refusal)
   clears it first. A throw or the run's time limit goes through SelfTestSteps' FAIL → `SelfTestExit.Quit`, and
   `OnDestroy` clears it on the way out. A failed or short clip quits the run (one clip per run), so a muted mixer never
   outlives it. A short pull (100 ms retry, then silence counted as `audio_short`), a gap of 240 ms or more
   (`audio_gap_max_ms`) and a native underrun each make `synced` false and fail the clip. A room change mid-clip is not
   special-cased. The clip keeps recording (by design: a shot may cross a door), and its OnDestroy still restores
   everything. Esc in a clip is a timeline `key=Escape` action. It is released after 6 frames and changes nothing in the
   audio path.
5. **Cost when off.** GameAudio's audio callback reads one more volatile bool. GameStateView.Tick does one nullable
   read. GameInput.Poll adds an int increment and one int built from bools. FallingWater adds one nullable compare.
   FieldLoopDriver's ReleaseStick is a bool test. None of these allocate or use LINQ or closures. The lambdas, LINQ-free
   `actions.Exists` and Lists are in ShowcaseClip, which only exists in a showcase run. IL2CPP: no reflection or Emit in
   runtime code. The AsyncGPUReadback lambda in FrameClip captures locals as before, managed only.
6. **Tests.** The stick test fails without b9c995e61 (reasoned above from the old body; the lane says it ran the
   mutation). The cap test fails if the cap no longer calls back or ends the wait. The gate test
   (`TheGameRunsOnlyAfterThreeUpdatesWithTheHoldsClear`) fails if a hold does not restart the count or if 2 updates are
   enough. No assert was weakened: no `-` line in the diff removes an Assert.
7. **Privacy.** The diff tracks no binaries, pictures, audio or game files: every changed file is C#, .meta or
   Markdown. There are no `/home/` paths. docs/dev-tools.md names `/data/shared/ffxu-runs/<lane>`, a generic shared
   path the doc already uses elsewhere. check-privacy: see the checks below.

## Fixes

- 4a5400250 `WarpWait.GameRunning` starts the count again when the update count goes back (a load). The test
  `TheGameRunsCountsAgainAfterTheUpdatesGoBack` was red before the fix (1/0/1/0 alone, `Expected: True` on the last step; red.xml) and green after it.

## Checks (numbers)

- `FFXU_UNITY_HOST=x-left tools/unity.sh check` on 145f0ff97: `FFXU compile ok`, exit 0 (check0.log); again with the
  fix: `FFXU compile ok` (check1.log).
- `python3 -I tools/check-test-filter.py --base ffxu-dev "ShowcaseClipTests|FrameClip|WarpWait|FieldLoop|AutoRun|QuitCodes|
  SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`: ok, selects both classes the branch grew
  (AutoRunUntilTests +56 lines, ShowcaseClipTests new).
- `FFXU_UNITY_HOST=x-left tools/unity.sh test EditMode` with that filter, on the fix: total 163 / passed 163 / failed 0 /
  skipped 0 (green.xml; ShowcaseClipTests 45, AutoRunUntilTests 37, AutoRunItemStopTests 23, WarpWaitTests 15,
  FrameClipTests 11, guards 31, DecalFlickerVerdict 1). The lane's run had 323/321/0/2 with a wider filter.
- New test alone, before the fix: 1/0/1/0 (red.xml).
- `python3 -I tools/check-privacy.py`: clean.
- Live run: not run. No finding needed one; the fix is a pure counter rule covered by the EditMode test.

## Follow-ups (not blocking)

- ShowcaseClip records straight through a room change. If a shot ever needs to refuse one, add the walk's map check to
  the frame loop.
- `PullFrames` sleeps 1 ms on the main thread per refused pull (up to 100 ms). It is fine for an offline capture. If
  the lockstep clock is ever reused live, this needs its own thread.
- `ShowcaseMath.HideOverlays` uses `Query().ForEach(lambda)`, which allocates a closure every 16th frame. This happens
  only in a showcase run.
- The scan test's line-shape rule (`held`/`capped` on the next line) is strict. Note it in WarpWait's docs so the next
  walker author knows.

## Left in .scratch/review-showcase-clips

REVIEW-PROMPT.md, this REVIEW.md, check/test logs and results (check0.log, check1.log, filter.log, red.log, red.xml, green.log, green.xml).
