ready ceb3405e3

# B469 wedding-dress-cloth: report

Branch `lane/wedding-dress-cloth`. Commits on top of cb629badb:
- ec30198fb: legs collide for every cloth piece, both sprays (the fix and its tests);
- 4abcaf665: `--md-run-stop=N` self-test option for run/stop clips;
- ceb3405e3: `docs/cloth.md`.

## Cause

The owner saw Yuna's heel come through the back panel of the wedding dress when she runs and in battle. The waist feathers also stayed turned after she stopped. There were three causes, all in B438's `ClothChains.cs` or next to it:

1. **Wrong frame for the leg side.** Each link's authored side of the thigh, shin and foot was read in the chain root's frame, which is the hips. With the thigh swung back and the shin kicked up, "behind the leg" in the hips' frame pointed into the knee, so the push went the wrong way. There was no foot capsule either. Only joint tips were tested, so a link could cut through the shin between two joints.
2. **Half the waist spray was rigid.** The spray's root bone branches. Only the named strand was driven, so its unnamed twin stayed rigid and the pair splayed apart. That is the "feathers turned at rest" look.
3. **No hair profile for the wedding models.** c043 and c121 had no party hair profile, so the wedding hair got no hair physics.

## Fix and the class it covers

There is now one rule for every chain that collides with a body. That covers drapes and ornaments, every costume and every character, so it is not a wedding special case:
- the thigh reads the authored side in the thigh's own frame (`RestInThigh`);
- the shin and foot keep the side the link's origin is already on, because cloth is one sheet; if that is unclear they use the authored side (`SideOf`);
- there is a new foot-to-toes capsule (radius 0.7 × the shin's);
- the shin and foot push a link whose segment cuts the bone, not just its joint tips (`PushLinkClearOfLimb`);
- unnamed sibling strands of a named chain's branching root are driven as `{name}.N`, with the same rules;
- c043 and c121 wear Yuna's party hair profile (B442/B225 hair physics).

Smoothness is unchanged. Chains still step at 120 Hz on game time, with substeps capped at 16, and are posed every drawn frame. Nothing new steps at 30 Hz.

## Tests that failed first

These are in `ClothSideTests` (EditMode). Each failed on cb629badb before the fix:
- the panel kick test: a link went 1.1 units through the leg at ×1 and ×4; it is now a 0.1 crease and never through;
- both sprays driven: before, only `<22>` was driven; now `<20,22>` are;
- sprays back to rest after run/stop at ×0.25, ×1 and ×4: before, they ended 15.2° off rest; now they are back within tolerance;
- the c121 hair profile: was null, now Yuna's.

## Checks

- `tools/unity.sh check`: compile ok.
- `tools/unity.sh test EditMode "Cloth|Hair|WeddingOutfit|Retarget|ModelDetail|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`: 340 total, 315 passed, 0 failed, 25 skipped. The skips are the real-model census tests, which need `FFXU_HD_CENSUS_DIR`.
- Sweep `7 15 27` on x-left, after player: 3/3 PASS, all exact map/update matches, worst mean RGB difference 9.18/255.

## Pictures and clips

Everything is under `.scratch/wedding-dress-cloth/`. All runs were on x-left with developer saves only.

- Run/stop clips used devsave 73 (bvyt09) with Yuna in the wedding dress, the third-person camera and `--md-run-stop=30`, at ×0.25, ×1 and ×2. There are before and after versions of each.
  - `mp4/{before,after}-{x025,x1,x2}.mp4`: 60 fps, cropped to Yuna.
  - `mp4/pair-x1.mp4`: before and after side by side.
  - `sheets/pair-{x025,x1,x2}.jpg`: 16-frame contact sheets, before on the left.
- Battle stance used devsave 105, battle 34,0,0, victory pose:
  - `clips/{before,after}-bat/*-c002-body.png`. After: the panel and feathers hang outside the legs, with no clipping.
- How to read them: at this crop size the before and after sheets look very alike. The heel poke-through lasts a frame or two in the middle of a stride and is hard to catch at 60 fps from the third-person boom. The failing-first tests above are the real evidence. The after clips show the feathers back at rest at every stop at all three speeds.
- The `--fps-cap=60` clips came out at 42.6–53.2 fps. Frames are recorded as drawn, and `frames.csv` gives real times.

## Cost

These are x-left benches, `--exclusive`, 20-second windows, Remastered look, Yuna in the wedding dress. Each pair is before (cb629badb fix files, same player otherwise) against after (ceb3405e3). Figures are ms, mean / p95.

| Scene | Main work − waits | Render thread | GPU |
|---|---|---|---|
| Battle 34,0,0 (devsave 105), before | 5.54 / 7.13 | 1.68 / 2.15 | 3.60 / 3.65 |
| Battle, after | 5.60 / 6.93 | 1.66 / 2.04 | 3.60 / 3.65 |
| Field bvyt09 (devsave 73), before | 4.43 / 6.24 | 0.91 / 1.25 | 3.21 / 4.36 |
| Field, after | 4.49 / 6.08 | 0.94 / 1.24 | 3.29 / 4.36 |

- Means are +0.06 ms on the main thread, and p95 is lower in both scenes. GPU is within +0.08 ms. That is flat within run noise.
- The JSONs are in `bench/`.

## Lua-first

Cloth runs inside the per-frame C# pose batch on the main thread, with zero allocations. It has no Lua hook, and adding one there would cost a call per chain per step. The knobs are C# constants and are listed in `docs/cloth.md`.

## Docs

`docs/cloth.md` is new. It covers:
- which of the four paths moves a piece;
- how the chain driver is built, stepped, collided and reset;
- the knobs;
- the tests and live pictures a change needs;
- past failures (B194, B208, B218, B247, B438, B469) and what each taught.

RULES.md has no related-docs list, so nothing links to it from there.

## Follow-ups

- The coupled-link scarf is still loose at ×4. This is the existing B438 follow-up and is not changed here.
- Heeled feet are B481.
- Model-detail clips come out upside down. Use `vflip` until it is fixed (known B438 follow-up).
- The `--fps-cap=60` self-test clips were recorded at 42.6–53.2 fps on x-left.
- The model-detail battle run (`--md-victory --md-clip`) writes the victory PNGs but no clip folder.
- The run/stop clips would show contact more clearly with a closer camera, for example a `--md-views=feet` clip mode.

## Owner check

In a build with this lane:
1. Load a save with Yuna leading and the wedding dress on (Esc › outfit).
2. Run in circles and stop sharply at game speed ×1, then ×2 and ×4.
   - Her heel should never come through the back panel.
   - The waist feathers should settle back to rest within about a second of each stop, both sprays together.
3. Do the same in battle: idle, attack and the victory pose.
   - The dress should stay outside her legs.
4. Her hair should sway gently when she turns, like her usual outfit.
