land with follow-ups
reviewed head 33f9282cd

# Review of B584 sins06-auron-pyreflies (Opus 5.5, high)

Lane code head 7fac5b951, REPORT 7e28d2053. Checked head 33f9282cd = lane + the two review fixes + the ffxu-dev merge. Review fixes are 32b33df26 and 0d27c4f93. ffxu-dev was merged at 33f9282cd and again at 36d382e2f (8b9cd1e66 touches only SelfTestRates.cs, which release 280 checked).

## Cause: confirmed

- The 8 `sins06-fp23` flies circle Auron's root. His framed body is 12-16 units nearer the camera than that root, so every fly is off the picture.
- Fly positions come from the same element matrices that pose the body. This is the game's own placement, and Classic draws none either.
- B581's near cap and fade are not the cause. `NearCapAndFadeGuardTheirEdges` already pins them.
- The keeper fix is generic, with no per-room code: copy the tracked flies' motion, shrink it round the framed body, spare capacity only, Remastered only.

## Findings and fixes

1. **Keepers sat on Auron's face (look).** Fixed in 32b33df26.
   - Cause: the anchor was 0.35 of the way into the body box's depth, so keepers drawn in front of the body covered his forehead and glasses in the lane's own sins06 still.
   - Fix: the anchor is now at the box's middle (`KeeperDepth` 0.5), and no keeper is nearer the camera than that depth.
     - The swirl's part toward the camera is removed. PyreSmoke's ZTest LEqual then hides keepers behind the body, and the rest show beside it.
     - `KeeperReach` went from 0.45 to 0.55, so more of the swirl falls beside the body rather than behind it.
   - Test `KeepersNeverComeNearerThanTheBodysMiddle` checks every keeper's view depth against the body box's middle. It fails on 7fac5b951 ("is nearer the camera than the body's middle") and passes after.
2. **A room-wide ambient swarm claimed every cutscene close-up (gate class).** Fixed in 0d27c4f93.
   - The gate needed any cutscene, a person filling half the picture's height, and the person's root within `swarmRadius + 0.5` of the swarm's middle.
   - A room-wide ambient swarm has a radius as wide as the room, so it covered every person. Rooms with ambient flies (Macalania, Guadosalam, the Farplane, Zanarkand) would grow keepers in every face close-up.
   - The REPORT's census says these rooms "never fire the gate". That is wrong for any cutscene there.
   - Fix: a swarm counts as gathered round a person only if its reach is at most `GatherReach` (1×) the person's drawn height.
   - Test `ARoomWideSwarmIsNoOnesAndKeepsNoFlies` uses the sins06 flies plus 4 flies spread over the room, all off the picture. It fails on 7fac5b951 (keepers > 0) and passes after: 0 keepers, and `CloseUpFrame` is refused.
   - The sins06 keeper test still passes, because Auron's own swarm is gathered.

## Checked with no change needed

- **Gates and leaks.**
  - `RuntimeBodies` refuses when PlayerControl, Battle or MapChange is set, so there are no keepers in player control, battle or during a room change.
  - Keepers come only from the Remastered path. F7 to Classic goes through `ClearAll`, as do `EnterLevel`, `KillForLevel` and `Kill` (quit).
  - `Tick` releases keepers when no flies remain.
  - When paused, dt is 0, so the keepers hold still and are not respawned.
  - Speed changes use the same per-update path. Keepers copy `LastRenderPos`, which is lerped every frame, so motion is smooth at ×1-×4.
- **Capacity.** Keepers use `Capacity − ActiveCount − companions` only, so real flies are never pushed out.
- **Cost.**
  - The tick has no per-frame allocations: lists and arrays are reused, with no LINQ and no closures.
  - NaN, empty-input and camera-inside-the-box cases are refused (`CloseUpFrameRefusesFarShotsAndBadInput`).
  - The code is IL2CPP-safe: plain structs, no reflection.
  - The lane's main-thread times were taken while x-left's CPU was 97% busy with other jobs, so they are not used here.
    - Judged on the GPU numbers and the paired before/after runs: B581 kill-burst GPU cost +1.16 → +0.69 ms (median), held-view GPU p95 3.66 → 3.82 ms, GC 0 B/frame.
    - Keepers only run in cutscenes, never in battle, so the kill path is unchanged.

## Checks

- **Fail-first** on 7fac5b951 with the two new tests: FieldPyrefliesTests 21 total / 19 passed / 2 failed / 0 skipped (`review/failfirst-EditMode.xml`, `review/failfirst.log`). Both failures were the new tests.
- **`FFXU_UNITY_HOST=x-left tools/unity.sh check`** on the fixed tree: `FFXU compile ok`, exit 0 (`review/check.log`).
- **`check-test-filter.py --base ffxu-dev`** with `FieldPyreflies|PyreSmoke|IntroFire|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests` (the lane's tests plus the source-scan guards): ok. It selects FieldPyrefliesTests (+238 lines, 21 tests).
- **EditMode with that filter** on x-left: 165 total / 165 passed / 0 failed / 0 skipped (`review/fixed-EditMode.xml`, `review/test.log`).
- **x-left linux64 build** of merged head 33f9282cd: `Succeeded (0 errors)` (`review/build.log`).
- **Live probe**: no picture of the new keeper placement.
  - Devsave 110, then story 3400 and `warp(325, 0)`, the same route the lane took.
  - The first warp ran while sins09 was still loading. The game showed `TK:Init Scene:325` but stayed in sins09.
  - A second warp was refused, so the probe timed out in sins09 with 0 flies (`review/live/player.log`).
  - Not a fault of this lane: the timing of the warp route. Its stills are in `review/live/probe/`; they show sins09, not the close-up.

## Follow-ups

- Run a live check on a build with these fixes, developer saves only. Only sins06 was run live, by the lane.
  - First shot: Auron's farewell in sins07.
  - Then the lane's census rooms: sins05-07, lmyt01, kino07, znkd05/06/07/10, dome00/01/03-06, ikai01/06/08, bvyt00/05/13, azit04, maca04.
  - Expect keepers where a swarm is gathered round one person, and none where flies spread over the room (GatherReach).
- Correct the lane REPORT's ambient-room census claim. After 0d27c4f93 those rooms keep no keepers in close-ups, because their swarms are spread over the room.
- Take a live still of sins06 at frame 2268 on the fixed head, to confirm keepers show beside and behind Auron at the middle depth. Warp only after sins09's room load is released.

## Owner check

In Remastered, play Dream's End (sins06) to the close-up of Auron. A few small, dim pyreflies should drift beside and behind him, and none should cross his face. Press F7: Classic shows none, as the game does. In Macalania or the Farplane, a cutscene close-up of anyone should show no extra flies.
