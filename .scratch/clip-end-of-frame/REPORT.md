ready d80ed37a8

# B455 clip-end-of-frame: clips record the drawn frame

Base `49d3767b4`; commits `d5542d77d`, `d80ed37a8`.

**Built**
- `FrameClip.Frame()` refuses the frame unless this frame's cameras have finished rendering
  (`RenderPipelineManager.endFrameRendering`). Refused: counted (`Refused`), a `refused,update,time` CSV row,
  trailer `# frames=N skipped=S refused=R`, one warning a clip.
- The two `LateUpdate` callers (airship radar clip, follow-smooth) now ask from a coroutine after
  `yield return new WaitForEndOfFrame()`. The radar clip's `update` column is the game update (30.1/s at ×1).
- `FrameClipTests` (11) + `EndOfFrameScan.cs`: refuse/count/warn-once, and a source scan pinning every
  `FrameClip.Frame` call to that path (comments and literals as prose; tested on planted sources).
- `docs/dev-tools.md`: `--airship-clip`, the rule.

Census (`census.txt`): Runtime `FrameClip.Frame` calls 25; off the path 2 before (FollowSmoothSelfTest.cs:229,
AirshipLanguageSelfTest.cs:485), 0 after.

**Commands and results**
- `tools/unity.sh check`: `FFXU compile ok`. `tools/unity.sh build linux64`: `Succeeded (0 errors)`.
- `tools/unity.sh test EditMode "FrameClip|Airship|BossBars|HoldRepeat|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`:
  106 total, 106 passed, 0 failed, 0 inconclusive (`test-final.xml`).
- Fail first: old callers, gate removed: 8 passed, 3 failed, both lines named (`test-frameclip-red.xml`); fixed 11/11.
  An earlier run was 104/106 (scan timeout on an empty regex alternative; fixed).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/clip-end-of-frame tools/xleft.sh run --timeout 240 -- --selftest-airship-lang
  --devsave=108 --assume-focus --airship-shots=shots --airship-navmap-probe --airship-clip --mute` (run
  `20261216-151947-2762826`, player from `d80ed37a8`): PASS; `clip-radar-x1`, `clip-radar-x3` 300 frames each, 0
  skipped, 0 refused; mean RGB **78.5**, **78.8** /255 (lowest frame 77.5; B451's black frames 1.6-8).
- Same prefix, `tools/xleft.sh run --timeout 240 -- --selftest-hold-repeat=clip --hold-repeat-clip=shots/hold
  --hold-repeat-clip-speed=4 --devsave=82 --shop-warp=307 --shop-actor=8241 --shop-choice=1 --assume-focus --mute`:
  PASS, 359 frames, 0 skipped, 0 refused, 11 steps each way at 13.2/13.4 Hz (B359: 13.1/13.3); mean RGB 37.7/255.

**Pictures not checked by me** (glm-5.4). For the lead:
`.scratch/clip-end-of-frame/live/still-radar-x1-0150.jpg` (also `still-radar-x3-0150.jpg`,
`still-shop-hold-0179.jpg`, `radar-x1.mp4`, `radar-x3.mp4`, `shop-hold.mp4`: 60 fps, upright, half speed).

**Known and next**
- 139 other immediate-mode `ScreenCapture` calls in Runtime; 39 are syntactically off the path (`census.txt`), mostly
  in helper methods needing tracing, 9 in `AntiAliasingSelfTest` after `WaitFrames(...)`. One shared recorder would
  close the class.
- BossBars' nested `FrameClip` is a different recorder, on the path: not folded.
- About 20 clip log lines print frames and skipped, omitting refused.
- B451's probe failed once under load (`radar speed mismatch: x1=0.51, x3=0.70`, another player on the box):
  `live/airship-load-flake-20261216-151611-2625745.log`.
- The scan knows a clip by declared name or `var x = new FrameClip(`; a cast would hide one.
- C#, not Lua: engine timing in a recorder.

**Left:** `.scratch/clip-end-of-frame/`, the evidence above. x-left run folders removed; its player stays.
