review selftest-stall: land with follow-ups
eea2aab0

Independent review (Opus high) of lane B128 at dbedfd44 (code 5f8edea7), merged with ffxu-dev twice
(ab0cf07e clean; 862bca14 with B129/B130, PcMenuBench conflict kept both sides: `_stall` and B129's report
fields; eea2aab0 docs only).

## Findings and fixes (one commit each)

1. **A room load was a stall** (c8a61088). Lane B95's room-load hold parks the game update for up to 15 s while
   a room's map and characters load. Every self-test whose motion is the game update (Besaid/sweep, Al Bhed,
   tutorial text, pose, sphere grid, ragdoll, pickup, load-hold, results-load-flash and others) could fail there
   after 5 s on a slow but healthy run; the lane's own sweep hit it on save 27 and patched only BesaidTest.
   `SelfTestProgress` now restarts a window that runs out while a room loads (the B95 hold, the game's map not
   drawn yet, or models pending), for at most `MaxHeldSeconds` (60 s) of one still stretch, so a load that never
   ends still fails. The planted stall opts out (`Held = () => false`) and stays at 5 s. Tests: a hold is not a
   stall but a hang after it is (both `Check` forms), a load that never ends still fails, no world = plain rule.
2. **Boot/field waits too short** (85c1d600). The waits for the game to boot and a developer save to reach the
   field watch nothing that moves, so their fixed limits replaced the old overall deadlines too tightly:
   PcMenuBench (release menu-open) 15 s where it had 240 s, ResumeControl (release walk) 60 s vs 180 s,
   Shop/Controls/HotkeyCapture/Pickup/FocusAudio/SkipFmv/MenuOver/TitleReload/SaveGuard/ResultsLoadFlash/
   ButtonPrompt/LoadHold/UiSelfTest 60 s, Formation 90 s, Effects/Save 30 s. A cold first archive read on a busy
   box can pass those. `SelfTestProgress.BootStallSeconds` (120 s, the old boot grace) is now the one limit for
   every such step, including the ops/cameras/layout/camera-cull boots. 23 files.
3. **Silent pass: frame counter as motion** (c9ee286e). While its room loaded, ModelDetailSelfTest reported
   `Time.frameCount` as motion, which moves every frame: a load that never ended ran to the overall timeout. The
   load is now its own step (`"<phase> room load"`, motion 0, boot limit).

Verified, no change needed:
- **Flag list:** `Boot.SelfEndingFlags` (`--selftest`, `--bench`, `--shot`, `--ux-shots`, `--world-frame-times`,
  prefix match) equals the union of ffxu-dev's three old lists (FpsHud, GameHost, SetupDiscovery);
  `--selftest-firstrun` is excluded only in `GameHost.IsToolRun`, as before (FpsHud and SetupDiscovery never
  excluded it). `--water-warp` and other non-ending flags are not matched. SelfEndingFlagsTests cover it.
- **Time source:** every caller passes `Time.realtimeSinceStartupAsDouble` (unscaled real time), so `--speed`
  and a paused game neither fake progress nor a stall; `now < _since` restarts the window. The helper is a plain
  object on a DontDestroyOnLoad tester, so a scene load does not reset it; a load is covered by fix 1.
  A minimized window: `BackgroundPower.Allowed` is false for self-ending runs, so it is not throttled.
- **Other frame-count motion:** PcMenuBench and DisplaySelfTest use `Time.frameCount`, but every such step has
  its own frame or time cap, so a hang still fails there. The Ops tests' per-frame `Progress()` callbacks sit
  inside waits with their own timeouts. Nothing else found ties motion to a clock.
- Mono and IL2CPP: the fixes use only plain C# (no reflection, no dynamic code).

## Checks

- Full EditMode before fixes (after merge ab0cf07e): 1918 / 1911 passed / 0 failed / 7 skipped.
- Full EditMode after fixes: 1921 / 1914 / 0 / 7. Filtered `SelfTestProgressTests|SelfEndingFlagsTests` 17/17.
- `tools/unity.sh check`: compile ok (also after merge 862bca14). `build linux64`: Succeeded, 0 errors.
- Live on 862bca14 (release.sh hosts/flags/timeouts, devsave 7, `--assume-focus --mute`, FFX_NO_STEAM=1):
  walk x-boss PASS 18 s; smoke x-left PASS 34 s; menu-open x-boss PASS (gates) 34 s; cameras x-left PASS 49 s;
  overdrive x-left PASS 126 s.
- `--selftest-plant-stall` x-boss: FAIL as intended, "PlantedStall stalled for 5 s in step planted: waiting for
  the planted stall to clear", whole run 15 s.
- Busy x-left (three players at once on the shared GPU): `--selftest-battle` PASS 35 s,
  `--selftest-resume-control` PASS 34 s; no false stall.
- `tools/xleft.sh sweep 7 15 27` on x-left, final build (eea2aab0, probe reverted): 3/3 self-checks PASS, 3/3
  exact map/update matches, 3/3 within 12/255; mean RGB 9.256 / 7.518 / 6.671 (save 15 was 6.896 in the lane's
  run; ffxu-dev's B129/B130 came in since, still well inside 12), 76 s.
- Final HEAD filtered EditMode `SelfTestProgressTests|SelfEndingFlagsTests`: exit 0 (Ok).

## Follow-ups

- **`--selftest-menu` on x-left fails in phase 2** ("UiSelfTest stalled for 15 s in step menu phase 2: waiting
  for the Items row to be selected"), 3/3 on x-left, PASS on x-boss (7 items). Not a lane bug: a probe build with
  the limit raised to 95 s showed the cursor at 0 for the whole 90 s (menu shown, mask 2, focus True), i.e. the
  field menu's Down tap is never acted on there. The old code reached its 100 s timeout at the same place; B128
  now reports it in 15 s. Same family as `--selftest-ux` phase 2 (pointer injection, known since B98).
- `--selftest-ux` phase 2 (B98, BACKLOG) as the lane reported.
- `MaxHeldSeconds` (60 s) and `BootStallSeconds` (120 s) are judgement calls from the old graces; if a cold
  x-left ever exceeds them, raise the constant rather than adding per-test limits.
