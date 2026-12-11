review gl-frame-times: land with follow-ups
reviewed head 32f83b7de; fixes b42a2ae6d d9aee4667 ce7f4cb9d 27a1b21fd 5d6f7df29 4f78cca96 791087c7c a06b70129

**Medium, fixed**
1. FrameTimeRing.cs:245-266, BugReports.cs:254 (d9aee4667): the GPU label blamed OpenGLCore on every platform; only Linux OpenGL is that case. Elsewhere 0 samples reads `unavailable (no GPU timing samples on <API>)`.
2. CameraCutsceneSelfTest.cs:1114-1150,1212 (ce7f4cb9d): the rule judged the mean only, so a camera over 1 ms worse at p95 passed. The p95 is judged from 200 scene frames a side. Free (the game held still) is marked not like for like.
3. CameraCutsceneSelfTest.cs:421-433,474,545 (27a1b21fd): talk-all spent its second round on a moment with no talk target.
4. CameraCutsceneSelfTest.cs:437-456,496-502 (4f78cca96): the game's things are talk targets too; on Besaid beach talk-all measured the save sphere's menu for 87 s. Objects are skipped now.

**Low, fixed**
5. BugReports.cs:1232 (b42a2ae6d): the `Sample()` fallback could never run (`IsFeatureEnabled()` is false in our players): removed.
6. BugReports.cs:1302-1309 (791087c7c): `--selftest-bug-report` without a save never timed out; it fails after 120 s with `the field never came`.
7. 5d6f7df29, a06b70129: report and doc wording.

**Checks.** Before: compile ok, EditMode 157/157. After: `FFXU compile ok`; EditMode "Bench|BugReport|FrameTime|Camera|BoxHold" `total="185" passed="185" failed="0"` (10 tests added); build `Succeeded (0 errors)`, player 791087c7. Live, on it:
- Vulkan (x-boss): `ffx selftest: PASS`, `GPU mean 1.784, p95 2.133, p99 2.184`.
- OpenGL (x-left `--api glcore`): `PASS`, `- GPU: unavailable (Unity provides no GPU timer on Linux OpenGLCore)`.
- Without a save: `FAIL (selftest-bug-report: the field never came ...)`, exit 1 after 120 s.
- talk-all on Besaid beach: `not walking to w18 (f001, kind 5)`, 18 talks, no menu, then FAIL by the under-30-frames rule (its talks are one line).

No sweep (nothing drawn changed). Privacy clean. Both boxes cleaned.

**Judged from code only:** Unity's manual on frame timing and Linux GPU time; `Costs.Line()` readers (tests only); `Tap()` without talk-all; no product code changed; OpenGL on Windows and macOS; the Great Hall with the fixed round logic.

**Follow-ups:** B231's same dead fallback (BugReports.cs:1198-1204); B221's per-frame `CaptureFrameTimings()` (CameraCutsceneSelfTest.cs:1013); the hall was not rerun with the fixed talk-all (Third + lock: +0.93 mean, +0.86 p95, close to the limit); Free has no like-for-like check.

Evidence, not tracked: `.scratch/gl-frame-times/logs/review-*` (gates), `logs/review-live/` (live runs, two report texts).
