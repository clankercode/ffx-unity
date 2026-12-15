ready 57f5e16d2

# B425 ko-body: KO'd bodies on the floor, legs that settle, and a battle camera that keeps them in view

Lane `lane/ko-body`, worktree `/data/projects/ffx-unity-wt/ko-body`, from ffxu-dev 88dadef9d, merged with ffxu-dev
(d1ebf60a3, no conflicts). Commits: 7f5357a27 (tests first), 2e882481d, d1b3c8373, 0e9a0657b, a9b4cfcbb, 757910c88,
c1c66f045, 57f5e16d2.

## Cause

1. **Propped up by cloth or accessory bones.** `RagdollPlan` weighed every skinned vertex, cloth included. A
   character's ribbons, sashes and coat tails (Rikku's sash, Yuna's obi, Auron's coat) became bodies with capsules
   around them. On the floor those capsules held the chest or hips up off the ground.
2. **Stiff legs.** Knee helper bones (a kneecap, or a second knee bone at the thigh's end) gave the thigh two child
   groups. The plan then made the thigh a "trunk" joint (no hinge), and the shin's end merged into a lone helper. So a
   leg had no knee that bends naturally and lay stiff, sometimes propped on its own foot.
3. **Asleep in the air.** PhysX puts a body to sleep once it barely moves. A heavily damped knee toppling slowly could
   do that in mid-air, and so could a body held on a step the floor had since moved from. Nothing woke it.
4. **Out of view.** The battle's own idle shot is framed for standing fighters. A body that falls sideways or
   backwards lands outside the frame or under the command menu and HP panel (the owner's report).

## Fixes, by brief item

1. **No party member or aeon sleeps off the floor or is held up by cloth or accessory bones**
   - `RagdollPlan`: cloth submeshes (`ClassicLibrary.Part.ClothSubmeshes`) still count in the model's size, but carry
     no weight. No body is made for a cloth bone and no capsule grows around cloth.
   - `RagdollDirector.Wake` (each step pair, in air only): a body with a sleeping part is woken if its lowest point is
     more than 3% of its size above the floor under it, or if any part's lowest point is more than 35% above it. Parts
     held that high are also set falling. This happens at most 8 times a fall, so a body truly held up (on another
     body or a fiend) still sleeps in the end. On a raised or sloped floor each part is measured against the floor
     under it (`AboveFloor`, `RagdollRig.Bottom`).
   - This is shared code for every rig the plan builds: party members, aeons and fiends alike (fix the class).
2. **Legs settle naturally**
   - While grouping, a light group with an end group below it takes that end in (the heaviest), instead of joining
     its parent. After grouping, an end lighter than a sibling within 5% of the model's size joins its parent. So the
     thigh is a limb root, the shin a limb middle and the foot hangs off the shin. The knee bends.
   - Pictures of all seven characters at rest: see Evidence.
3. **KO'd body off screen, FFXU's own battle camera: pull back or widen within limits, never fight a game camera,
   setting on by default**
   - `Runtime/Cameras/KoFraming.cs`, called from `StateView3D` once a frame after the game's camera is set. It acts
     only while the battle shows its own idle shot (`OwnShot`: not moving, nothing pending, nobody acting, not a
     close-up, `BattleCameras` valid). It steps the camera back along its view (at most 3 body sizes), then widens the
     view if stepping back is not enough (at most 15° more, never past the widest). It eases in and out and lets go
     at once when the game moves its camera. While it adjusts, `IsGameCameraActive` reads false, so nothing else
     treats the shot as the game's.
   - The HUD counts: the bottom-anchored panels now shown (command menu, tabs, help box, party HP;
     `BattleHudView.CollectKeepOuts`, direction Up) are covered corners of the frame. A body under one is "out of
     view", and the fit steps back until every point is clear of them. This was found live: the first version's
     census said "whole body in frame" for bodies hidden behind the command menu.
   - Setting "Keep KO'd fighters in view" (Options › Game, on by default); `--ko-framing=on|off`.
   - Test hook `--ragdoll-shove=N` pushes a simulated KO sideways, so a census can make a body land off screen.
4. **Tests that fail first; fix the class.** See Tests. The rules live in the shared plan, the wake step and the
   framing, not in per-character tables.

Why C# and not Lua: this is a physics and camera hot path (every physics step, every frame), with no allocation
allowed. What is exposed is the setting and the `--ko-framing` / `--ragdoll-shove` flags.

## Tests (fail before, pass after)

- `Tests/EditMode/KoBodyTests.cs` (11 tests), written first (commit 7f5357a27 against stubs):
  `.scratch/ko-body/before.xml` 10 run, 3 passed, 7 failed. The failures were cloth weight, knee helper,
  asleep-above-floor, asleep-on-floor with wakes capped, frame step-back (×2) and widening at limits.
- The HUD-cover test (`ABodyInFrameButUnderTheCommandMenuCountsAsOutOfViewAndTheShotStepsBackUntilItShows`) also
  failed first: `.scratch/ko-body/before-covers.xml` 11 run, 10 passed, 1 failed ("it steps back").
- `SettingsChoiceGroupsTests`: the new Game-page row.
- After, brief filter plus `KoBody|SettingsChoiceGroups`: `.scratch/ko-body/after.xml` 201/201.
- After merging ffxu-dev: `tools/unity.sh check` ok. Filtered run 201 tests, 0 failed, 1 not passed
  (`UiOrderTests.NoRuntimeCodeMovesALayerUnconditionally`, stopped by the real-data guard because the owner's live
  player wrote settings.json during the run). Rerun alone: 9/9 (`.scratch/ko-body/after-merge.xml`,
  `test-uiorder-rerun.log`). This is a flake from the environment, not from the lane.
- `RagdollSelfTest` census (live) gained checks:
  - lowest part on the floor;
  - highest part's bottom within limits (not propped);
  - parts woken;
  - "the KO framing keeps the whole body seen (in the frame, clear of the HUD)".
  `--ragdoll-clip` now also records each census fall (57f5e16d2).

## Evidence (developer saves only; x-left; stills and clips I looked at)

- Flat ground, devsave 58, battle 8 (Besaid shore), all seven characters in three parties. All PASS 13/13: lowest
  part ≈0.00, raised within limits, nothing woken.
  - party a: Rikku / Yuna / Lulu
  - party b: Tidus / Auron / Kimahri
  - party c: Tidus / Yuna / Wakka

  Sheet `.scratch/ko-body/flat-rest-sheet.jpg`; stills `.scratch/xleft/census-flat-{a,b,c}/`. Bodies lie flat, knees
  bent, no ribbon or sash holding a chest up.
- Sloped ground, devsave 82, battle 57,0,1 (Calm Lands grass; Tidus / Yuna / Wakka): PASS 16/16, every part on the
  slope. Sheet `.scratch/ko-body/slope-rest-sheet.jpg`; stills `.scratch/xleft/census-slope/`.
- Framing on vs off, same battle (party a):
  - On: PASS 15/15, all three bodies seen.
  - Off (`--ko-framing=off`): PASS 13/13, but all three are "NOT SEEN in the drawn frame". They are hidden under the
    command menu, which is the owner's report.

  Sheet `.scratch/ko-body/framing-on-off.jpg`; stills `.scratch/xleft/census-flat-a2/`, `census-flat-a2-off/`.
- Clip of the camera keeping a body in view (60 fps, frames read bottom-up on Vulkan, flipped when encoded):
  `.scratch/ko-body/census-b1-framing.mp4` (Yuna), `census-b5-framing.mp4` (Lulu), `census-b6-framing.mp4` (Rikku).
  Contact sheet `.scratch/ko-body/clip-b1-sheet.jpg`: Yuna stands behind the command menu, falls, and the shot eases
  back until she lies in view beside the menu. After the hand-back it returns to the game's own shot. Run
  20261216-052244: PASS 16/16, all three "seen".

## Cost (x-left RX 5700 XT, 1861×1024, `--ragdoll-cost=10`, devsave 12, battle 34, 3 bodies; exclusive GPU)

Ragdolls' own time a frame, at 60 fps:

| build | falling | lying | first-frame alloc |
|---|---|---|---|
| release 202 (base, no lane) | 0.365 ms | 0.214 ms | 2,704 B |
| lane, framing on | 0.401 ms | 0.260 ms | 2,704 B |
| lane, framing off | 0.436 ms | 0.245 ms | 2,704 B |

So the lane adds about +0.04-0.07 ms of physics a frame while bodies fall and +0.03-0.05 lying. This comes from the
extra knee joints and the wake checks.

Uncapped frame work, mean (p95), 3 KO vs none:

| build | main thread | render thread | GPU |
|---|---|---|---|
| lane on | 2.922 (4.522) vs 2.920 (4.434) | 1.553 (1.879) vs 1.505 (1.885) | 3.248 (3.517) vs 3.165 (3.609) |
| lane off | 2.832 (4.558) vs 2.851 (4.548) | 1.574 (1.928) vs 1.605 (1.939) | 3.226 (3.611) vs 3.278 (3.618) |
| base 202 | 2.946 (4.685) vs 2.865 (4.478) | 1.553 (1.918) vs 1.574 (1.924) | 3.225 (3.562) vs 3.231 (3.601) |

The frame work is flat within run-to-run spread. The time between frames sits beside it: lane 4.770 vs 4.638 ms,
base 4.729 vs 4.743. KoFraming itself allocates nothing per frame (fixed arrays, a reused list).

Both lane cost runs fail the self-test's two cost gates, and so does the base build:

- "nothing allocated a frame": 2,704 B in the first falling frame, the same on release 202 without the lane. This is
  BACKLOG's known B133 follow-up (1,968 B then).
- "under 0.4 ms falling": lane 0.401 and 0.436, against base 0.365. The falling mean includes frame 0's one-off 6 ms
  (the session's first physics steps). Without that frame all three sit under 0.4. The lane's added joints account
  for the difference to base.

## Left over

- The pull-back can be large. With three bodies behind the command menu it reaches the 3-body-size limit plus
  widening (flat-a2: Yuna back 49.5 ×1.66, Lulu 61.7 ×1.69, Rikku 49.0). In one Lulu case it hit the limits
  ("reachable False") and the body was still seen. A follow-up could shorten it by also moving the shot sideways,
  away from the menu.
- The cost gate: the falling mean is at or just over 0.4 ms with the lane, and the first-frame 2,704 B allocation is
  older than the lane. The owner can accept the new cost, or a follow-up can warm up the first fall (the B133 item)
  so frame 0 drops out of the mean.
- Aeons share the same plan and wake code but were not run live in this lane. Summons in census are a follow-up
  (`--ragdoll-census` covers party fighters only).
- Review: the glm54 sub-reviewer died on gateway 530s before writing REVIEW.md, and the lead stopped it (the lead
  runs the independent review). Its last note was not a defect but a question it was checking: `Fit` can report
  "unreachable" for a body under a HUD corner even when some widening would have cleared it, because stepping back
  and widening are searched in order, not jointly (the step-back vs corner test is not monotonic). Live, this showed
  once (Lulu, flat-a2), and the body was still seen. Worth a look in the independent review.

## Cleanup

Run folders cleaned on x-left and x-boss (`tools/xleft.sh --host … clean --all`, both FFXU_XLEFT_DIR folders). No
owner saves were loaded or copied.
