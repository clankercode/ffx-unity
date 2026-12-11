blocked 20a0f12dc
The removal is complete and green and lands on its own: 30 dead `FrameTimingManager` captures gone from 28 files, the two live uses kept with their reason (`b47f0bc97`, `345945bbe`). Not done: the hall rerun through the proposal scene and the FMV. Six runs from the Q-68 save copy never reached c005's talk, so none reached the proposal scene, and the hall table below has no like-for-like numbers (§4). `ffxu-dev` is merged (`2325713df`). The report commit is the one on top of `20a0f12dc`.

# B239 timing-leftovers: dead frame-timing code and the hall rerun

Worktree `/data/projects/ffx-unity-wt/timing-leftovers`, branch `lane/timing-leftovers`, base `76cbfb6eb`. Logs: `.scratch/timing-leftovers/logs/`.

## 1. Commits

| sha | what |
|---|---|
| `b47f0bc97` | removes 28 of the 30 `FrameTimingManager` captures, in 26 files: 181 lines, pure removal |
| `345945bbe` | removes the other two captures (`BenchTest.cs`, `BackgroundTest.cs`) and says why the two live uses stay (`UpscalerSelfTest.cs`, `BenchTest.cs`, `docs/dev-tools.md`) |
| `aa3ea1091` | talk-all rules, made for the hall rerun: no Confirm while the player has the control (`TalkAllTaps`); a walk the game cuts short is no talk (`TalkCutShort`); one EditMode test each; `docs/dev-tools.md` |
| `2325713df` | merge of `ffxu-dev` at `606bb1fc2` (docs and two landed reports only; `docs/dev-tools.md` auto-merged) |
| `20a0f12dc` | two comments of `aa3ea1091` now say only what the runs showed |

## 2. The class of every `FrameTimingManager` use (measured)

A temporary probe, not committed, compared `FrameTimingManager.CaptureFrameTimings()` + `GetLatestTimings(1)` with the `ProfilerRecorder` counters on the same frames. `enableFrameTimingStats` is 0 on both boxes. The command lines and the two probe lines of the first two bullets were in the runs' logs (`.scratch/xleft/*.log`), which are no longer in the worktree after the run folders were cleaned (§6); kept are `logs/probe*-*.out` (the box, the display, the exit code), the third run's log `logs/probe3-xboss-vk.log` (line 1616) and the third probe's code, `logs/probe-benchtest.patch`.

- Vulkan, x-boss hidden, Besaid bench, 4283 frames: `ffx ftm-probe: Vulkan, Frame Timing Stats False, frames 4283, CaptureFrameTimings + GetLatestTimings(1) > 0 on 4283, gpuFrameTime > 0 on 4150; struct values raw min/mean/max: gpu 0.958661/1.125035/2.174171, render thread 0.219618/0.386176/2.348264 …; recorders ms mean over the same frames: gpu 1.125 (n=4150), render 0.386 (n=4283)`. The same counter, never a second source. Frame by frame over 4433 frames: `a GPU time from both the counter and FrameTimingManager on 4241, the counter only on 96, FrameTimingManager only on 96 (inside a run of 2 or more frames without a counter reading: 0), neither on 0`. The size and direction of the offset between the two sources were not measured.
- OpenGLCore, x-left windowed 1280x720, 2140 frames: `ffx ftm-probe: OpenGLCore, Frame Timing Stats False, frames 2140, CaptureFrameTimings + GetLatestTimings(1) > 0 on 2140, gpuFrameTime > 0 on 0; … render thread 1.408733/2.074542/4.08766 …; recorders ms mean over the same frames: gpu 0.000 (n=0), render 2.075 (n=2140)`. Where the recorders have no GPU time, `FrameTimingManager` has none either.
- `FrameTimingManager.IsFeatureEnabled()` is False on both; the code in `BugReports.cs` that it guards never ran.

So every fallback was dead in the same way: it could only repeat the counter the recorders give, or add nothing. Windows and D3D were not measured.

## 3. Removed places, and what stays

Removed, 30 statements in 28 files. Under `unity/FFXUnity/Assets/FFXU/Runtime/`; line numbers at `76cbfb6eb`, those of the statement (of its `FrameTiming[1]` buffer). The same list is in `.scratch/timing-leftovers/removed-places.txt`.

- `Debug/BugReports.cs` 1198-1206 (134)
- `Effects/Remaster/FxSelfTest.cs` 279-287 and 594-602 (402)
- `Field/ClickToMove/ClickToMoveSelfTest.cs` 1236-1241 (1208)
- `Look/AmbientOcclusion/SsaoSelfTest.cs` 858-862 (819)
- `Look/AntiAliasing/AntiAliasingSelfTest.cs` 570-575 (515)
- `Look/FallingWater/FallingWaterSelfTest.cs` 321-325 (298)
- `Look/Foliage/FoliageSelfTest.cs` 1003 (957) and 1128 (1113)
- `Look/FrameGen/MovieFrameGenSelfTest.cs` 1008-1013 (981)
- `Look/GroundShadows/GroundShadowSelfTest.cs` 340-345 (292)
- `Look/Hair/PartyHairSelfTest.cs` 190-195 (148)
- `Look/LiveLook/LiveLookSelfTest.cs` 241-245 (205)
- `Look/ScreenPasses/ScreenBench.cs` 125 (71)
- `Look/Underwater/UnderwaterSelfTest.cs` 289 (261)
- `Look/Water/WaterSelfTest.cs` 785-789 (757)
- `Map/MapSelfTest.cs` 572-577 (523)
- `Modding/FollowSmoothSelfTest.cs` 469-473 (451)
- `Modding/ModsSelfTest.cs` 539-543 (515)
- `SelfTests/BackgroundTest.cs` 142-150 (55)
- `SelfTests/BenchTest.cs` 406-414 (63)
- `SelfTests/CameraCutsceneSelfTest.cs` 1011-1019 (90)
- `SelfTests/CutsceneSmoothSelfTest.cs` 534-542 (43)
- `SelfTests/F11MovieFillSelfTest.cs` 676-681 (648)
- `SelfTests/HdSleevesSelfTest.cs` 612-616 (565)
- `SelfTests/RagdollSelfTest.cs` 803-808 (66)
- `SelfTests/TutorialSelfTest.cs` 481-485 (459)
- `UI/Battle/BattleUiSelfTest.cs` 875-879 (89)
- `UI/Battle/PortraitSelfTest.cs` 554-559 (500)
- `UI/Battle/WeaponGroupSelfTest.cs` 703-708 (658)

Stays:

- `Look/Upscale/UpscalerSelfTest.cs`, two sites (around lines 546 and 852): `FrameTimingManager` is the only GPU source of `--upscaler-cost`; without it that measure has none.
- `SelfTests/BenchTest.cs`: the log line `frame timing stats {FrameTimingManager.IsFeatureEnabled()}`. It gates nothing.
- `Debug/FrameTimeRing.cs` (a doc comment) and `docs/dev-tools.md` (text).

No test was added for the removal: no logic remains. Two tests cover the talk-all rules.

## 4. The hall rerun: blocked

Every run: `.scratch/timing-leftovers/hall.sh LABEL Game,Third` or `Game,First`. That is `tools/xleft.sh run --timeout 540 --size 3440x1440` (x-left clamps the window to 1861x1024) with

`--loadpack=<lane folder>/pack/guad06-q68 --selftest-camera-cutscene --speed=1 --look=remastered --language=en --assume-focus --camera-cutscene-seconds=420 --selftest-timeout=480 --camera-cutscene-modes=<modes> --camera-cutscene-lock --camera-cutscene-walk=4000 --camera-cutscene-talk-all --camera-cutscene-until-movie --movie-trace`

The save is the read-only copy of the owner's Q-68 quick-save that B221 and B237 used (26,880 bytes, sha256 prefix `febbeaeccf800c1d`). No `--exclusive`: a run with the movie is about 400 s, over the 300 s limit. The first four runs asked for 360 s and 460 s.

Seven runs (six with talk-all, `hall-plain-third` without), none through the proposal scene or the FMV:

| runs | player at | other players' GPU use (the xleft.sh line) | through the FMV |
|---|---|---|---|
| `hall1-third`, `hall1-first` | `76cbfb6eb` | 2.3 % / 2.9 % on average, 76.6 % / 38.8 % at most; focus lost 2 / 7 times | no |
| `hall2-third`, `hall2-first` | `76cbfb6eb` | 5.3 % / 2.8 % on average, 40.5 % / 40.6 % at most; focus lost 15 times in `hall2-third` | no |
| `hall-plain-third`, no talk-all | `76cbfb6eb` | 0.8 % on average, 1.3 % at most | no: waits for the player |
| `hall3-third`, `hall3-first` | `2325713df` | 0.8 % / 0.8 % on average, 1.4 % / 1.1 % at most | no |

The two clean runs on this lane's player. They are **not like for like**, see below.

| run / camera | scene frames | work mean / p95 / p99 (worst) ms | render mean / p95 / p99 (worst) ms | GPU mean / p95 / p99 (worst) ms | own minus Game, work mean / p95 | FMV |
|---|---|---|---|---|---|---|
| `hall3-third`, Game | 1,320 | 5.45 / 8.79 / 9.99 (16.8) | 1.11 / 1.40 / 1.57 (3.0) | 4.50 / 5.01 / 5.36 (5.7) | | none |
| `hall3-third`, Third + lock | 395 | 6.95 / 9.92 / 10.37 (17.9) | 1.19 / 1.50 / 1.82 (2.1) | 3.96 / 4.68 / 4.73 (5.1) | +1.50 / +1.14 | none |
| `hall3-first`, Game | 1,290 | 5.55 / 8.87 / 9.66 (16.8) | 1.11 / 1.37 / 1.47 (1.7) | 4.53 / 5.01 / 5.36 (6.2) | | none |
| `hall3-first`, First + lock | 394 | 5.43 / 8.43 / 9.29 (12.0) | 1.16 / 1.45 / 1.60 (1.6) | 4.41 / 5.12 / 5.26 (5.9) | -0.12 / -0.45 | none |

- `hall3-third`: `GPU during the run: others 0.8% on average, 1.4% at most (03:34:35 gnome-shell:1.4), over 187 samples; GPU busy 24% on average; shader clock 800-800 MHz, memory clock 100-875 MHz; box CPU busy 19% on average, 26% at most`
- `hall3-first`: `GPU during the run: others 0.8% on average, 1.1% at most (03:41:58 gnome-shell:1.1), over 187 samples; GPU busy 24% on average; shader clock 800-800 MHz, memory clock 100-875 MHz; box CPU busy 18% on average, 25% at most`

Why these are no camera cost. In both runs the own camera drew none of the first scene, the 25 s dialogue from event frame 329 to about 1090. Of the windows that one camera drew alone, Game has 4 there (463 and 433 scene frames) and the own camera 0 (`python3 -I .scratch/timing-leftovers/windows.py <log> "<camera>" 1100`). The own camera's windows come after it, in the short talks and the gaps between them. The two rows of a run are different moments of the event. The probes named in the window lines are equal within ±0.03 ms (`hall3-third`, mean over windows: `fx.tick` 0.83 vs 0.84, `pose/actors_total` 0.42 vs 0.39, `fx.build-all` 0.34 vs 0.36). The +1.13 ms of mean work over all windows is outside them, and these windows cannot say whether the camera causes it. No cause is claimed, so nothing was changed.

**With no talk-all the event waits for the player after 157 scene frames** (`hall-plain-third`): the intro runs 157 scene frames, then the player holds the control for the rest of the run (Game 7,924 frames, 157 in the scene; Third person 7,656 frames, 0 in the scene). The proposal scene and the FMV come only by the talks.

What the runs show. Event frames are the same in `hall3-third` and `hall3-first`, within 6.

```
walk c006/w3 from (-29, -38)    scene at  329    the 25 s dialogue
walk c007/w5 from (-1, -59)     scene at 1112
walk c002/w1 from (13, -26)     scene at 1182
walk c004/w4 from (33, -32)     scene at 1299
walk c003/w6 from (35, -45)     scene at 1384
walk c005/w2 from (9, -115)     scene at 1758    the next walk line still says "from (9, -115)"
round 2: c003/w6 1796, c006/w3 1874, c005/w2 2361 (from (-9, -64); the next walk says "from (-13, -64)"),
         c007/w5 2436, c002/w1 2488, c004/w4 2606, then "done in /map/guad/guad06/ after round 2"
```

B237's run that reached the FMV (`/data/projects/ffx-unity/.scratch/landed/gl-frame-times/logs/hall2-third.log`, code at `7b239d793`) went c006/w3 329, c007/w5 1700, then its second pass c007/w5 2780, c002/w1 3056, c004/w4 3404, c006/w3 4515, c005/w2 4814 (from (-4, -58); the next walk says "from (-41, -63)"), c003/w6 5376, the proposal scene, `movie opened PRO_us.webm at 248.4 s`. There talk-all came to c005 from beside c006. Here it meets c003 first, the nearer from (35, -45), and comes to c005 from (9, -115).

Known and not known:

- Measured: the walk line to c005 is followed by "started scene" with the player still where the walk began; c005 counts as talked; the run goes through round 2 and ends without the proposal.
- Measured, `hall3-third`: window 14 (Game, ending at event frame 1718) has the game in control for all of it; window 15 (Third person, 47.6 s) has the player in control for 8 % of its frames; the scene is logged 40 event frames (1.3 s) after window 14.
- Measured in the review, the same in all four runs on this lane's player (`hall2-*` at `76cbfb6eb`, without the two rules; `hall3-*` at `2325713df`, with them). Each gap counts event frames from the window the walk follows:
  - Round 1's walk to c005 from (9, -115) begins when window 15 breaks on the control's return, and `c005/w2 started scene` follows 2-3 event frames later (1767 to 1769, 1740 to 1743, 1756 to 1758, 1750 to 1752). The leader cannot have walked. `TalkCutShort` logs nothing, so the walker was no longer walking, or had not started, when the game took the control.
  - Round 2's walk to c005 from (-9, -64) ends 453-454 event frames after window 18 (1919 to 2373, 1891 to 2344, 1908 to 2361, 1901 to 2354): 15.1 s at 30 a second, the walk loop's own limit of 15 s. The leader is 3-9 units on (`hall3`: 3-4, at (-13, -64) / (-12, -64)), and the scene is logged right after the limit. It was no stick walk (a stick walk gives up 1.5 s after the leader stops making way), and the stand's is the only Confirm talk-all gives there (the 2 s of taps after a walk; the walk's own Confirm comes only on arrival). So the game did not take the control by itself in that gap, and that scene is not c005's talk.
- Not measured: why the leader stands still toward c005 from (-9, -64) for 15 s, and what ends the walk at once from (9, -115). The log has no line for the walk itself: the result of `StartWalkToTalkTarget`, its stop reason, whether the walker confirmed and the stick walk's movement are not logged. c006 stands 9 units from (-12, -64).

What the talk-all change did and did not do (`aa3ea1091`):

- Did: no Confirm at a camera switch or in a window while the player has the control. The loop of one-line talks after "done" is gone: `hall2` had 214 and 216 own-camera windows (3,029 and 3,167 scene frames), `hall3` has 7 Third person windows (395 scene frames) and 394 First person scene frames.
- Did not: reach c005. `TalkCutShort` logged nothing in `hall3` (0 lines): the walk to c005 did not end as a walk the game cut short. `hall2-third` and `hall2-first`, run before the rules, take twelve walks to the same characters and end the same way (the gaps above): the rules changed where the run taps, not where it ends.

**BACKLOG-ready note: talk-all cannot reach c005 in the Great Hall (guad06, Q-68), and its Confirm at the stand then starts another scene.**

- Symptom: `--camera-cutscene-talk-all --camera-cutscene-until-movie` from the owner's Q-68 save copy ends `ffx selftest: FAIL` with `rule: --camera-cutscene-until-movie asked, movie seen=False, closed=False`. Six of this lane's runs, at ×1 and 1861x1024 (four without B239's two talk-all rules, two with); B237's own three runs reached the FMV. The B239 hall table (Third and First through the proposal scene and the FMV) is still open, and so is the p95 question for Third (B237: +0.93 ms mean, +0.86 ms p95 over 3,339 scene frames, close to the 1 ms limit). B237's numbers are the latest there are.
- Found (the event-frame gaps above, the same in four runs): c005 is never walked to. From (9, -115) a scene starts 2-3 event frames after the window that broke on the control's return. From (-9, -64) the walker runs its 15 s limit and moves the leader 3-9 units, and the scene starts right after the limit: the stand's Confirm is the only one talk-all gives there. Both times talk-all logs `c005/w2 started scene` and counts c005 as talked. B237's `hall3-free.log` (the main tree's `.scratch/landed/gl-frame-times/logs/`) has the same step from (9, -115), and there the game kept the control from it until the FMV; B237's `hall2-third` reached c005 by a real walk from beside c006 ((-4, -58) to (-41, -63)).
- Evidence: the event frames and positions above; `logs/hall3-*.log` and `logs/hall2-*.log` in the lane's `.scratch`.
- To do:
  1. Log each walk: the result of `StartWalkToTalkTarget`, `LastStopReason`, whether the walker confirmed (`ConfirmsSent`), the leader's place and the event frame at the start and at the end, the stick walk's end.
  2. Give the stand's Confirm only when the walker confirmed or the stick walk arrived within the target's talk range. A walk that ends elsewhere is no talk, as a cut-short walk is: leave the target un-talked and log it.
  3. Come to c005 from beside c006, where B237's walk began ((-4, -58)), or take the farthest un-talked first, so c003 is met after c005. Find what the first leg of the path from (-9, -64) steers the leader into.
  4. Then rerun `hall.sh` with `Game,Third` and `Game,First` and fill the table. For a like-for-like table the own camera must also draw part of the first scene; it drew none of it in both runs here.

## 5. Checks

| check | result |
|---|---|
| `tools/unity.sh check` | `FFXU compile ok` at `345945bbe` (`logs/check-final.log`), at `aa3ea1091` (`logs/fix2-check.log`) and at `20a0f12dc` (`logs/check-head.log`) |
| `tools/unity.sh test EditMode "Bench|BugReport|FrameTime|Camera|BoxHold"` | 185 / 185 at `345945bbe` (`.scratch/unity-EditMode.rZMSrobB.xml`); 187 / 187 at `aa3ea1091` (`.scratch/unity-EditMode.Apvne4Hw.xml`: `testcasecount="187" result="Passed" total="187" passed="187" failed="0"`). `20a0f12dc` changes two comments only. |
| `tools/unity.sh build linux64` | `FFXU build linux64: Succeeded (0 errors)` at the removal (`logs/build-final.log`) and at `2325713df` (`logs/fix-build.log`) |
| `python3 -I tools/check-privacy.py` | `privacy: clean` before each commit (`logs/privacy-a.log`, `-b.log`, `-c.log`, `-d.log`) |
| hall runs, ×1, 1861x1024 | 6, none through the FMV (§4) |
| `tools/xleft.sh sweep 7 15 27` | not run: nothing drawn changes |

One EditMode run failed on the way (186 / 187, `.scratch/unity-EditMode.38Onn6ti.xml`): the new `AWalkTheGameCutsShortIsNoTalk` reused a set that still held another worker. The test's setup was wrong, the rule was right.

## 6. Commands

```
tools/unity.sh check
tools/unity.sh test EditMode "Bench|BugReport|FrameTime|Camera|BoxHold"
tools/unity.sh build linux64
tools/xleft.sh sync
FFXU_XLEFT_DIR=/data/shared/ffxu-runs/timing-leftovers .scratch/timing-leftovers/hall.sh hall3-third Game,Third
FFXU_XLEFT_DIR=/data/shared/ffxu-runs/timing-leftovers .scratch/timing-leftovers/hall.sh hall3-first Game,First
python3 -I .scratch/timing-leftovers/windows.py .scratch/timing-leftovers/logs/hall3-third.log "Third person"
git add <files>; python3 -I tools/check-privacy.py; git commit
git merge --no-edit ffxu-dev
FFXU_XLEFT_DIR=/data/shared/ffxu-runs/timing-leftovers tools/xleft.sh --host x-left clean --all
FFXU_XLEFT_DIR=/data/shared/ffxu-runs/timing-leftovers tools/xleft.sh --host x-boss clean --all
```

`hall1-*`, `hall2-*` and `hall-plain-third` ran the same `hall.sh` with `--camera-cutscene-seconds=360 --selftest-timeout=420` and `--timeout 460`; `hall1-*` also with `--camera-cutscene-tap=0.2` and without `--assume-focus`, `hall-plain-third` with `HALL_TALK_ALL=0`. The runs before `hall.sh` existed used `tools/xleft.sh run` directly.

## 7. Not verified, and for the next lane

- `FrameTimingManager` on Windows and D3D; the offset between its values and the counters.
- `--upscaler-cost` was not rerun; its two kept sites are unchanged.
- The hall table and Third's p95 stay open until talk-all reaches c005 (§4).
- The save copy `pack/guad06-q68` and the run folders are deleted from both boxes.
