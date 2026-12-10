review hair-blend: land with follow-ups
reviewed head 7de58d82

## Findings and fixes (branch tip 11d1bd3be, four commits)

1. **The close-up camera looked at the face from "behind"** (4bdb4d0bf, self-test only).
   `PoseSelfTest.cs:489` `FacingOf`, `:544` `Facing`, `:633` `LogShot`; test `PoseCloseUpTests.cs:28`.
   The camera took `Root.forward` for the way the face points. The characters are built facing -z of their root
   (y-down bind pose, the root rolled half a turn about z, which leaves z alone), so `Root.forward` is the back of
   the head. Every lane still named "back" is a front and every "front" is a back: `t000` is behind and above,
   `t180` is in front. The lane's owner check ("fringe edges soft, hair not darker") was read on the face.
   Now: facing = -`Root.forward`; each shot logs eye, head, facing, the offset along the facing and above the head;
   a shot asked from behind that stands in front logs an error (none in 12 runs, 48 shot lines).
   Test: a root rolled like the models, four yaws; behind is behind, front is front.

   *How sure is the facing?* Four independent reads agree, one does not:
   - your reading of the lane's sheets (the `+forward` side shows the face);
   - the game's character space faces -z (`Animation/StandInHumanoid.cs:149`), and the game turns a model by yaw;
   - the bind poses of the cached party models: toes ahead of heels and head ahead of neck are -z for c001-c005,
     c101-c105 (`rv/py/facing.py`, on the 32 readable models);
   - the new after player's `t000` (front) matches the lane player's `t180` (front) to 4.4-5.3/255.
   The read that does not: the method you suggested, hair-card centre against skin centre in the head band
   (`rv/py/faceway.py`). It says -z for c001, c004, c005, c101, c104, c105 and c102, but +z for c002 and c003:
   Yuna's standard model has solid hair (the bun, in the skin material) behind card fringe in front of her face.
   The sign depends on where a model keeps its cards, so it is not a facing test.
   *The mesh read in the player is weak and I did not fix it:* in the 8 standard-model runs it finds no readable
   skinned mesh ("no skinned mesh"); in the 4 HD runs the head-ahead-of-neck vector is 73 degrees off the facing
   (ahead by 0.27 of 0.94, mostly sideways). The facing itself is the build convention. Follow-up 3.

2. **Cards cast no shadow any more** (862f6a215). `ShadowSettings.cs:146`, `ClassicLibrary.cs:369`;
   tests `HairBlendTests.cs:246` and `ShadowRuleTests` (back to its R7 text).
   The lane turned the caster off for every card to keep the hair from shadowing itself. 142 of the 829 models are
   cards only (134 blended, 8 coverage: c802, c803, c807, c812, c813, c816, c817, n999 among them) and lost their
   shadow on the ground; Tidus (c001) is 63 % cards by triangles (skin of arms and legs), c102 39 %, m339 50 %.
   ClassicLibrary now names the cards (`IsOrderedCard`); cards cast and receive as while they were drawn opaque.
   What it costs: hair cards shadow the hair again, 6/255 of luma at the back of the HD hair on the lane's own
   numbers (SSAO, 10, stays off). On the face the hair's shadow was 0/255 (HD) and 1-4/255 (standard).
   This is a product call, so: BACKLOG entry "Hair cards shadow the hair" and both states in pictures:
   `pics/oa-rem-hd-swayoff/closeup-c002-02-t000.png` is the lane rule (no caster), same camera as my
   `pics/rva-rem-hd-swayoff/closeup-c002-02-t180.png`.

3. **The 86 lenses were not unchanged** (d33169d1a). `ClassicMaterials.cs:113` `IsOrderedCard`, `:251`;
   `ClassicLibrary.cs:351`. The card band took them: queue 3100 -> 30xx and shadow receive 0 -> 1, so blended scene
   parts behind a lens were depth-rejected by it. Lenses are out of the card ranks and keep 3100, no shadow (B40).

4. **Cloth copies keep the card state; now a test** (11d1bd3be). `HairBlendTests.cs:294` through the real
   `ClothView.Bind`: blend, depth write, queue, cut, cull, `FFX_CHAR_GLASS`, caster. No code change.
   Player dumps agree: after, standard c002: 14 cards `b=5/10 q3099..30xx GLASS casts` (11 of them ClassicCloth).

5. **Lane docs**: all front/back labels and their luma tables in `PICTURES.md` and `REPORT.md` are swapped.

## Camera numbers (every run the same; `pics/rva-rem-hd-swayon/player.log`)

- root forward (0.96, 0.28); facing used (-0.96, -0.28); head (18.02, 15.01, -92.01).
- `t180` behind: eye (42.38, 27.68, -85.03): -25.33 along the facing, 12.67 above the head (27.0 degrees down).
- `t000` front: eye (-6.33, 27.68, -99.00): +25.33 along the facing, 12.67 above.
- clip frame 0 = `t180`; frame 59 (turn 210): -21.94 along, 12.67 above.

## Pictures for the lead (before = a7b3d1a6 + the camera fix, after = 11d1bd3be; both full builds)

Sheets, each row one setting, left before, right after:
- `sheets/rv-owner-back-above.png`: the back of the head from behind and above (`t180`), all six settings.
  **This is the owner's view nobody has seen yet.**
- `sheets/rv-owner-front.png`: the same head from the front (`t000`).
- `sheets/rv-clip-rem-std-swayon.png`, `rv-clip-rem-hd-swayon.png`, `rv-clip-rem-hd-swayoff.png`: six clip frames
  (0, 12, 24, 36, 48, 59), top before, bottom after, turned upright. Frame 0 is the dark transient (below).

Single pictures, for SET in rem-std-swayon, rem-std-swayoff, rem-hd-swayon, rem-hd-swayoff, cla-std, cla-hd and
P in rvb (before), rva (after), all under `.scratch/hair-blend/pics/`:
- `P-SET/closeup-c002-02-t180.png`: the back of Yuna's head from behind and above, 1920x1080.
- `P-SET/closeup-c002-02-t000.png`: her face from the front, same height.
- `P-SET/clip-closeup-c002-02/0000.jpg..0059.jpg`: the camera turning 180 -> 210 degrees; rows bottom first.
- `P-SET/watch-03.png`, `watch-end-04.png`: the game's own third-person view before the close-up (97.1 and 97.2
  mean luma before and after: the scene itself did not move).

Luma 0-255, whole frame / centre 30 %, before -> after (pixels changed by more than 8):

| setting | back (`t180`) | front (`t000`) | clip frame 0 |
| --- | --- | --- | --- |
| rem-std-swayon | 32.2/36.4 -> 25.0/28.3 (39.5 %) | 25.7/30.5 -> 20.6/24.6 (14.3 %) | 47.5/54.0 -> 40.0/45.4 |
| rem-std-swayoff | 30.2/34.1 -> 29.6/33.5 (0.7 %) | 24.0/28.4 -> 23.6/28.2 (0.3 %) | 46.0/52.2 -> 45.0/51.1 |
| rem-hd-swayon | 27.4/36.4 -> 22.5/30.1 (15.2 %) | 22.6/22.0 -> 19.1/18.7 (5.6 %) | 44.1/58.9 -> 37.7/50.6 |
| rem-hd-swayoff | 31.9/42.3 -> 34.9/46.8 (4.0 %) | 24.7/24.0 -> 26.6/26.1 (1.9 %) | 47.5/63.5 -> 49.2/66.5 |
| cla-std | 52.0/57.7 -> 52.0/57.8 (2.6 %) | 32.8/40.1 -> 32.8/40.2 (0.5 %) | 51.5/57.7 -> 51.6/57.8 |
| cla-hd | 52.0/57.7 -> 52.0/57.8 (2.0 %) | 32.8/40.1 -> 32.8/40.2 (0.2 %) | 51.6/57.7 -> 51.6/57.8 |

- With sway off the back of the standard hair is 0.6 darker, the HD hair 3.0-4.5 lighter (no SSAO, shadow back).
- Classic is unchanged in luma; 2-3 % of pixels moved (the card edges).
- **Sway on: the stills and clip frame 0 are a transient.** In the after player the first frames after the close-up
  camera is placed are 15 % darker (frame 0: 40.0 against 47.5); from frame 15 on both players give the same
  frames to 0.1 (47.2 / 46.5 / 46.2 / 46.5 at frames 15, 30, 45, 59). The base player has no dip. I did not find
  the cause. Follow-up 2. Judge sway on from clip frames 12 and later.
- Back views differ between any two runs more than front views (the party stands behind her, animations not
  locked): 10.9-12.0/255 between my after `t180` and the lane's `t000`.

## Checks

- `tools/unity.sh check`: exit 0 ("FFXU compile ok (dotnet: 15 projects, 23s)").
- EditMode `ClassicMaterials|Material|Hair|HairBlend|Cloth|PoseCloseUp|Backface|ShadowRule`: 131 total,
  127 passed, 0 failed, 4 skipped (lane head: 128 / 124 / 0 / 4; +3 tests).
- Two full players, `build linux64 --full` each, "Succeeded (0 errors)", DLL strings verified.
- 12 headless x-boss runs with the owner's save (`--loadpack`), all exit 0; 0 camera errors.
- Sweep `7 15 27` on x-left with the after player: 3/3 PASS, 3 exact map/update matches, 3/3 within 12/255,
  median / worst mean RGB difference 6.895 / 9.184 (lane: 6.895 / 9.224).

## What else I checked, and what was judged from code only

- Order and edges (code): queues are fixed per model at load (3020-3099, at most 35 cards in a model against 80
  slots), depth written, so hair over hair cannot swap with the camera; equal queues across models are harmless.
  Post-transparent cards keep 3790/3800. Every blended character pass is SRC_ALPHA / INV_SRC_ALPHA with the write.
- The 1723 opaque materials are unchanged: state, cull, cut and queue take the same code as before; the lane's
  after census has them opaque. The 86 lenses are as before now (finding 3).
- Hard cuts: none left on a card (cut is the pass's, or 0.125 for coverage). Coverage passes without MSAA: FFXU
  emulates coverage by plain blending, so MSAA off, SMAA, FXAA and OpenGL all draw the same soft edge. In the game
  an alpha-to-coverage pass without MSAA is a hard cut near 0.5 (PS2 look); a Classic fidelity decision for you.
- Cost: nothing per frame. The rule, the ranks and `IsOrderedCard` run when a model's materials are built.
  `BindPoints` reads the meshes once per close-up, in the self-test only.
- Code only: ActorFader (cards keep blend and queue), battle portraits and the party picker and spoils draw lists
  (sorted by queue; cards after their opaque parts), TargetMask and TargetId passes (before the card output),
  hidden parts (per-submesh cut), fades and the petrify look, backfaces (cull unchanged by this review),
  HD faces (B158: coverage parts cast again at cut 0.125, drawn blended), hair roots (B198) and sway (B185: not
  touched; the sway seam stays the lane's open item).
- Not pictures, only reading: SSAO and the depth-normals prepass do not see cards (transparent band), nor do the
  opaque depth and colour copies (water on wading characters, target pick by depth). See-through circles read
  bones. `PortraitOutlineMask` can leak outline inside a body whose texture alpha lies between the cut and 0.84.

## Follow-ups

1. Hair cards shadow the hair again (BACKLOG "Hair cards shadow the hair"): your call from
   `rv-owner-back-above.png` rows 3-4 against the lane's `oa-*` `t000` stills. A hair-only rule needs the sway
   lanes' strand data (B185, B198).
2. With sway on, the first frames after a camera cut are darker in the after player (above). Not understood.
3. The in-player mesh read of the facing is weak: read hair-card and skin centres from the materials, or drop it.
4. Cards get no SSAO and no depth: with MSAA on, real alpha-to-coverage (the game's way) would give both.
5. B191's still clip (`--pose-clip-still`) now frames the body from its real front quarter; older pictures of it
   were from the back.
6. The sway seam at the back of the HD hair (the lane's open item) is unchanged by this review.

Cleaned: the review's run folder on both boxes (`clean --all`), the owner-save copy, 12 run folders.
Players kept for you: `.build/player/rv-base-linux64` (a7b3d1a6 + camera) and `rv-after-linux64` (11d1bd3be).
