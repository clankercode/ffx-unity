land with follow-ups
reviewed head 7fc59a46c
The code lands as it is: 30 dead `FrameTimingManager` captures removed from 28 files (a pure removal; the lane's compile log is clean and its EditMode filter is 187 / 187), and two talk-all rules with two real tests, which run only in the self-test and only under `--camera-cutscene-talk-all`. What does not land is the hall rerun (item 2 of the brief). Its BACKLOG note was true but stopped short; it is fixed in `ba46025a9` (REPORT.md only). `ba46025a9` is the only commit on top of the reviewed head. No code changed, so `tools/unity.sh check` and the EditMode filter were not run again.

# Review B239 timing-leftovers

Worktree `/data/projects/ffx-unity-wt/timing-leftovers`, branch `lane/timing-leftovers`, reviewed at `7fc59a46c`. `ffxu-dev` is `606bb1fc2`, also the merge base, so the lane has all of it. No player ran and no image was opened.

## 1. The removal: good

- `grep -rn FrameTimingManager unity/FFXUnity/Assets` leaves three kinds of line, each with its reason: the two live calls in `Look/Upscale/UpscalerSelfTest.cs` (548-549 and 854-855, `--upscaler-cost`'s only GPU source, each with its comment at 546 and 852), the header log line `SelfTests/BenchTest.cs:286` (`IsFeatureEnabled()`, which gates nothing), and comments (`Debug/FrameTimeRing.cs:251`, `SelfTests/BackgroundTest.cs:138`, `BenchTest.cs:282` and `406`). `FrameTiming[]` stays only at `UpscalerSelfTest.cs:77`. `enableFrameTimingStats: 0` is at `ProjectSettings/ProjectSettings.asset:160`.
- 30 `CaptureFrameTimings()` calls are gone from 28 files. `b47f0bc97` has 28 of them, in 26 files: 181 lines out, none in. `345945bbe` has the other two (`BenchTest.cs`, `BackgroundTest.cs`) and adds 14 comment lines. `20a0f12dc` rewrites two comments. The report's table put all 30 in `b47f0bc97`; fixed.
- Each removal took only the fallback. The variable it filled (`g`, `gpu`, `gpuMs`, `render`, `renderMs`) is read on the next lines, so nothing is left unused. No `_timingsBuffer` or `_frameTimings` remains; `timings` remains in `BenchTest.cs` only as its `List<Timing>` of recorders, which is another thing. No `#if` or `using` line is among the diff's lines.
- The final compile log (`.scratch/unity-CompileAll.log.e6HOpAkI`, 03:46) has no error and no unused-variable warning in the 28 files. Its 8 CS0169 / CS0414 / CS0219 warnings are in files the lane did not touch.
- Read closely: `BenchTest.cs` (the header line and `Sample`), `Debug/BugReports.cs` (`RecordFrameTime`), `FxSelfTest.cs` (2 sites), `BackgroundTest.cs`, `FoliageSelfTest.cs` (2), `CameraCutsceneSelfTest.cs` (`Measure`), `LiveLookSelfTest.cs`, `BattleUiSelfTest.cs`, `ScreenBench.cs`, `UnderwaterSelfTest.cs`, `MapSelfTest.cs`, and the two kept sites of `UpscalerSelfTest.cs`. The other 17 files by their diff. `BenchSamples.cs` was not touched.
- What the fallbacks gave, by the kept probe line (`logs/probe3-xboss-vk.log:1616`: Vulkan, stats off, 4433 frames): `FrameTimingManager` and the GPU counter have a GPU time on the same frames within one frame (both 4241, the counter only 96, the manager only 96, and none of the 96 inside a run of two or more frames without a counter reading). Where the counter was valid the fallback never ran. Where it was not, it could at most add a neighbouring frame's number, which fits the two equal 96s. So on Linux no measure lost a real value.

## 2. The talk-all rules: good

- (a) `TalkAllTaps` (`CameraCutsceneSelfTest.cs:454`) is called at the camera switch (313) and in `Measure` (1010). (b) `TalkCutShort` (461) is called once, at 589, when the walk loop ends. Those are the only callers. The class installs only under `--selftest-camera-cutscene` (120), and without talk-all `TalkAllTaps(false, ...)` is always true: the old taps. None of it runs in normal play.
- (a) holds at both call sites. One Confirm is left while the player has the control, by design: the stand loop (604-610), the 2 s of taps after a walk. That is the one that starts the hall's scenes (section 4).
- (b) can fire. `GameHost.Update` (execution order -1000) refreshes the view and the walker ticks in `LateUpdate`, so in the frame the game takes the control the coroutine still sees `IsWalking` true.
- The tests are real: each fails on its first assertion with the old behaviour. Both are in `.scratch/unity-EditMode.Apvne4Hw.xml` (187 / 187) and in neither `rZMSrobB` (185 / 185) nor `wS8kEF30`. The failed run `38Onn6ti` (186 / 187) is `Expected: <empty> But was: <3>` on the test's own line 497: a wrong set-up, as the report says.
- No off-by-one and no stale state. `_talked`, `_talkedInRound` and `_talkedEver` go back to what they were before the walk, `talkedEverBefore` is read after the round reset, and a room change resets all three.
- In the logs the rules do what the report says. Own-camera windows: 214 and 216 in `hall2-third` / `hall2-first` (3029 / 3167 scene frames), 7 and 7 in `hall3-third` / `hall3-first` (395 / 394).

## 3. The report's claims

- The class measurement. The 4433-frame line is in `logs/probe3-xboss-vk.log:1616`, word for word as quoted. The other two lines the report quotes (Vulkan, 4283 frames, GPU mean 1.125 from both sources; OpenGLCore, 2140 frames, 0 with a GPU time) are no longer in the worktree: their run logs (`.scratch/xleft/*.log`) went with the run folders, and the `.out` files hold no command line. Those two numbers could not be checked again. What supports them is the kept line and B237's note at `Debug/FrameTimeRing.cs:250` (on Linux OpenGLCore neither source gives a GPU value). The report's false pointer ("the command lines are the first lines of `logs/probe*-*.out`") is replaced in `ba46025a9`.
- EditMode 185 / 185 (`rZMSrobB`, 02:35) and 187 / 187 (`Apvne4Hw`, 03:33), read from the XMLs. The 185 ran before `345945bbe` (02:36), the 187 before `aa3ea1091` (03:33:49). The merge `2325713df` brings four doc and report files only, `20a0f12dc` two comments, and `logs/check-head.log` (03:46) says `FFXU compile ok`.
- The hall. The table has seven runs, not six (fixed). All ran at ×1, 1861x1024, Vulkan; `hall1-*`, `hall2-*` and `hall-plain-third` on `76cbfb6eb`, `hall3-*` on `2325713df`. Game's scene frames are 1320, 1290 and 157 of 7924, as the report says. The B237 numbers the note cites are in B237's `hall2-third.log` (+0.93 ms mean, +0.86 ms p95, 3339 scene frames). The per-window numbers of the hall3 table were not added up again.

## 4. The BACKLOG note: fixed in `ba46025a9`

The note named three candidates for why the walker did not move, none confirmed. The logs say more. In all four runs on the lane's player (`hall2-*` without the rules, `hall3-*` with them), counting event frames from the window each walk follows:

- Round 1's walk to c005 from (9, -115): the scene is logged 2-3 event frames after window 15 broke on the control's return. No walk happened, and `TalkCutShort` says nothing, so the walker was not walking when the game took the control.
- Round 2's walk to c005 from (-9, -64): 453-454 event frames after window 18, which is 15.1 s at 30 a second, the walk loop's own limit. The leader is 3-9 units on. The scene comes right after the limit, and the only Confirm talk-all gives there is the stand's. So the game did not take the control by itself (that candidate is out), and `c005/w2 started scene` is another character's scene both times.
- B237's `hall3-free.log` has the same step from (9, -115), and there the game kept the control from it to the FMV. B237's `hall2-third` reached c005 by a real walk from beside c006.
- `hall2-third` and `hall2-first` take the same twelve walks to the same characters as `hall3` and end the same way. The two rules changed where the run taps, not where it ends.

The note now carries these and four steps: log each walk; give the stand's Confirm only when the walker confirmed or the stick walk arrived, else the walk is no talk; come to c005 from beside c006 or take the farthest un-talked first; rerun and fill the table.

## Fixes

- `ba46025a9`, REPORT.md only: the BACKLOG note and the "Known and not known" list as in section 4; §1's table (28 captures in 26 files for `b47f0bc97`, the other two in `345945bbe`); §2's pointer to the probe logs; §4's "six runs" to seven. Privacy check clean.

## Follow-ups

1. BACKLOG: the hall note at the end of REPORT §4, as fixed. The hall table and Third's p95 stay open.
2. Talk-all's stand Confirm after a walk that did not arrive (the note's step 2). A small change in `TalkAllNext` for the lane that takes the hall; it needs player runs.
3. `--upscaler-cost` is the one measure that still reads the GPU time through `FrameTimingManager` (`UpscalerSelfTest.cs` 548 and 854). It could read the `GPU Frame Time` counter as the other benches do, which would leave no call in the tree. Optional.
4. The new comments (`BenchTest.cs` 282 and 406, `BackgroundTest.cs` 138) and `docs/dev-tools.md` say `FrameTimingManager` gives "these same counters' numbers" without "on Linux". It was measured on Linux Vulkan and OpenGLCore only, as REPORT §7 says; Windows and D3D are open.
5. `TalkCutShort` makes the run walk to the same character again each time the control returns. A character whose approach starts the same scene again is tried until the run's time is up. Self-test only.
6. For lanes: copy the lines a report quotes into `logs/` before cleaning the run folders. Two of the three probe lines here can no longer be shown.

## Not verified

- The two probe lines that are gone, Windows and D3D, `--upscaler-cost` (not rerun, as the lane says), and the per-window numbers of the hall3 table.
