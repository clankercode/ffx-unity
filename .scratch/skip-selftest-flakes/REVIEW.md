land with follow-ups
reviewed head 341c24f87

# B456 skip-selftest-flakes review (Opus, medium)

Implementer ready at 85d64aa94 (code f5c8280a3). Merged ffxu-dev as ff0fcff61; the merge brought no native change.

## Findings

1. **Masking, skip restart wait (no hiding).** After cancel, the wait lasts at most 3 s (`RestartWaitSeconds`). A restart
   that is still refused after that fails with "took no restart within 3s" and names the refusing rule. A skip
   that ends by itself before the cancel fails at once. Only a late frame inside a running skip is waited for. The
   rule was written inline, so no test covered it; it is now `RestartWait(ready, skipping, waited)` (fix 2).
2. **Masking, host-cost battle wait (no hiding).** The battle wait still needs the battle flag. Otherwise it fails
   with "never started" or with the game's own `err` answer. FieldBack only delays the request until the field is
   back; nothing turns a failed entry into a pass or a skip.
3. **Bug: the game's reason could be lost (fixed, fix 1).** `ffxu_request_results` empties the queue when read.
   `WaitLine` (the 2 s trace line) also read it, so an `err no battle after 600 updates` that arrived between two
   wait frames went only to the log. The wait then sat out 60 s and said "never started" instead of failing at
   once with the game's reason. That is the masking the brief asks about, on the failure-message side.
4. **Fast-fail message: OK after fix 1.** Live 7b@1,7b@2,7b@4 now fails 10 s into the battle wait with
   `the battle was not started: err no battle after 600 updates (asked 1 times)` plus the full state and
   `requests: ...` line.

## Fixes

- eeb9403ab `one reader of the battle answers`: the battle wait is the only reader and keeps every answer it reads;
  the trace line prints them. Test `HostCostTests.OnlyTheBattleWaitReadsTheGamesAnswers`: on the old HostCostTest.cs
  HostCost ran 4 passed / 1 failed (this test), and 5/5 pass on the fix.
  (`.scratch/.../review/mut2.log`; the first try, mut.log, died in Unity's build backend, "Internal build system
  error ... binlog", not a C# error.)
- 341c24f87 `restart wait as a tested rule`: `CutsceneSkipSelfTest.RestartWait` + test
  `ARefusedRestartStillFailsAndOnlyALateOneIsWaitedFor`: Go when ready; Wait at half the limit; a planted refusal
  just past the limit gives Refused; a skip that has ended gives SkipEnded; limit ≤5 s. Behaviour unchanged. The
  "fails before" here is that the old harness had no rule to call: the test does not compile against it.

## Checks

- `tools/unity.sh check`: ok (exit 0) on the fixed tree.
- `tools/unity.sh test EditMode "CutsceneSkip|HostCost|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`:
  131/131 passed.
- Live on x-left (FFXU_XLEFT_DIR=/data/shared/ffxu-runs/skip-selftest-review, player synced from 341c24f87, developer
  saves only):
  - skip self-test save 71: **PASS** (bvyt04, 3.29 s).
  - skip self-test save 72 (rerun after the merge): **FAIL**, `timed out in phase 2 (map=195 bvyt10, control=False,
    skipping=True)`. The start and the **restart both succeeded** (input let go / held again in the log). The
    skip then ran through bvyt12 → 05 → 06 → 10 while the player drew at ~1.3 fps (~750 ms between frames) for
    the whole scene, with only 5-10 ms of frame work. No stall check fired: the scene was moving, slowly, and the
    200 s limit ran out first. x-left load average was 6.4 at the time. This is not the restart-refusal class
    this lane fixes; see follow-up 2.
  - host-cost `7b@1,7b@2`: **PASS** (save7b-x1 5.00 s, 121 updates).
  - host-cost `7b@1,7b@2,7b@4`: **FAIL fast as expected**: battle wait 10.0 s, `err no battle after 600 updates
    (asked 1 times)`, state bsil00, control=True, no loads, speed 1.

## Follow-ups (BACKLOG)

1. **7b@4: the third battle is never taken (cause outside this lane; ~30 min, read-only on native).**
   `Battle(3,0,0)` is asked at frame 616. After 600 updates the host gives up with "asked 1 times". So
   ffx-host's request set `g_BtlExe` (0x0112a8e2)=1 once and the flag **stayed 1 the whole time** (re-raises
   happen only once it drops to 0). Meanwhile `BTL_STATUS` (0x0112a8e0) stayed 0, on bsil00 with control and no
   loads. `MsBattleProcess` (0x00790c10) calls `MsBattleExe` only when status==0 and EXE is set, and only inside
   an update with `Sg_GetCurExecFrames() > 0`. So either:
   (a) MsBattleExe ran and returned without starting, e.g. `ms_battle_exe_set_index` gave size 0, or
       MsBtlReadManage was still busy with the previous battle's read (it ended in the ×2 window); or
   (b) MsBattleProcess never ran for those updates (exec frames 0 after a battle exit at ×2).
   Not confirmed. Next step: a native probe that logs MsBattleExe's entry/return and exec frames for the 600
   updates after the request. FFXU writes 0x0112a8e2 nowhere except ffx-host's request (cutscene_skip.rs only
   reads it as BATTLE_PENDING).
2. **Save 72 skip self-test slow-run timeout.** The phase 2 timeout is wall time (`selftest-timeout`). A slow
   player (~1.3 fps here, x-left load 6.4) cannot finish the bvyt scene chain in 200 s even though nothing
   stalls. Either give the long skip chain a budget in game updates instead of seconds, or find why this run drew
   at ~1.3 fps with ~10 ms of frame work (the box or the GPU lock: worth one run with `--exclusive`).
3. The `selftest-timeout` FAIL line could print updates per second and frames per second so a slow box can be
   told apart from a stall without reading the log.

## Clean-up

x-left run folder emptied (`xleft.sh clean`, 472 MB). Local x-left run logs (.scratch/xleft, 7.9 MB) are kept as
evidence for this lane; the mutation file copies in .scratch/skip-selftest-flakes/review are scratch only.
