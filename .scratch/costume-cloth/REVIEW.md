land with follow-ups
reviewed head 33f7d84d9

# B438 costume-cloth: review (Opus high)

Reviewed lane/costume-cloth at 36572bb9e (report d346e76d4), merged with ffxu-dev (base 1cb59c446 is an ancestor).
HEAD for the comparisons is build 214 (1cb59c446). I ran the lane and HEAD players side by side on x-left with
developer saves only.

## Findings

1. **Cloth ran slower than game time at ×4 (FIXED, 33f7d84d9).** `ClothChainDriver.Tick` capped one step at
   0.05 s and the Verlet substeps at 8. At ×4 a frame carries 4/60 s (60 fps) or 8/60 s (30 fps) of game time, so
   drapes ran at three quarters or half of game speed: they trailed and swung slowly. StateView3D already passes
   only game time, capped at 0.25 s, so Tick now takes all of it with up to 16 substeps. That keeps ×4 at 30 fps
   at 1/120 s a substep. Test `ClothSideTests.AScarfKeepsGameTimeAtFourTimesSpeed`: 0.81 off before the fix,
   passes after (bound 0.35).
2. **Hair cards before SSAO: no double darkening, no halo.** The card cores move to AfterRenderingOpaques and get
   a depth-normals pass, so SSAO sees them once. Lane vs HEAD pictures (cmp/, left HEAD, right lane):
   - Kimahri Remastered, front and back: the mane is shaded, not a flat grey band. No dark rim or halo where the
     cards meet the sky or the walls.
   - Tidus's hair from behind: the same.
3. **Classic is drawn as before.** Kimahri and Tidus close-ups in Classic match HEAD. The only differences are
   animation timing between the two runs.
4. **OpenGL and MSAA paths work.**
   - Vulkan + MSAA 4×: PASS.
   - OpenGL Core: PASS, lane and HEAD.
   - OpenGL Core + MSAA 4×: PASS, lane and HEAD.
   - Each picture looks right: no missing cards, no black rims, no depth artefacts.
   - Lane vs HEAD mean RGB difference: GL front 2.5, GL back 5.6, GL+MSAA 5.8/8.3. That is the mane shading plus
     the party's idle pose.
   - My first two "GL" runs were hidden tmc runs. Those take `--headless` and ignore `--api`, so they ran on
     Vulkan; the log shows "Forcing GfxDevice: Vulkan". They are kept as runs/*-wasvk and are not counted.
     The counted runs above are windowed, and their logs show "Forcing GfxDevice: OpenGL Core".
5. **ClothChains.**
   - Game time: ×1, and ×4 after the fix, is tested and watched live. Paused, dt is 0. Each link steps only when
     `dt > 1e-6`, so a paused frame holds the last pose without stepping, and nothing builds up.
   - Turning: the wedding battle clips at ×1 and ×4 have a largest frame-to-frame change of 4.07 / 4.04 on the
     lane against 5.85 / 3.71 on HEAD. No pops.
   - Resets:
     - Room loads and battle swaps release the actor node to the pool, and `ClothChains.Reset()` clears every
       chain (StateView3D).
     - Camera cuts and look switches pass `cut`, which snaps the chain to rest.
     - ClothMode Off un-initialises the chain.
   - NaN guards:
     - dt is clamped to [0, 0.25] first.
     - A non-finite world scale falls back to 1.
     - A non-finite tip or velocity snaps that link to its target direction with zero velocity.
     - I found no path that lets a NaN reach a bone.
6. **RetargetFingers.**
   - It runs for every canonical swap at rig build, so it covers wedding, FFX-2 and stand-in models.
   - It allocates only at build time; nothing per frame.
   - A model with no game finger bones falls back to following the hand, which is clean.
   - The stand-in (a single mitten bone) takes this fallback, so its fingers don't curl. It is a developer switch
     only, so this is a follow-up.
   - The B116 HD-hands path is untouched. The B439 wedding tests pass.
   - Live: in battle 34 the wedding Yuna's right hand grips the staff, where HEAD's hand is flat. The same at ×4.
7. **+19 draws are needed.** One depth-normals draw per hair-card-core submesh. The SRP batcher can't merge them
   with the colour pass, because the prepass runs at a different point in the frame. They cost about +0.03 ms GPU
   (see Cost).
8. **Heeled feet: not fixed (30 min box).** RetargetRig.Build anchors to bones only. The wedding shoes sink 0.051
   into the floor in kami00 (stock 0.014). The owner's nagi00_a float needs a repro first. Follow-up below.

## Fixes

- 33f7d84d9 `lane(costume-cloth): review: cloth keeps game time at x4`: ClothChains.cs + ClothSideTests.cs
  (test red first at 0.81, then green).

## Checks

- `tools/unity.sh check` on 33f7d84d9: FFXU compile ok, exit 0.
- Filtered EditMode (the lane's filter + ClothSide) on 33f7d84d9: 346 total, 321 passed, 0 failed, 24 skipped,
  1 inconclusive.
  - The inconclusive is ClothFallbackTests.EveryPartyClothPartIsDriven. It is a census test, skipped without
    FFXU_HD_CENSUS_DIR. Its after-test guard also saw the owner's live player (PID 1206887) rewrite
    settings.json. That is the environment, not the lane.
  - Unity's exit 2 comes from that inconclusive.
  - AScarfKeepsGameTimeAtFourTimesSpeed passed.
- Live, x-left, developer saves 52, 105 and 7, lane vs HEAD (build 214):
  - Kimahri close-ups (c004), Remastered + Classic: PASS.
  - Tidus close-ups (c001), Remastered + Classic: PASS.
  - Wedding Yuna, battle 34, ×1 and ×4: PASS.
  - Vulkan MSAA 4×, OpenGL Core and OpenGL Core MSAA 4×: PASS.
- Sweep 7 15 27: 3/3 PASS, 3 exact map/update matches, mean RGB 9.224 / 6.891 / 6.681.

## Cost

x-left, `--exclusive`, `--bench=battle --devsave=7 --battle=8,0,4 --look=remastered`, 1861×1024, RX 5700 XT
(Vulkan). Two rounds, HEAD and lane alternating. All times are ms, mean / p95.

| run    | main work   | render      | GPU         | draws | GPU during the run                     |
|--------|-------------|-------------|-------------|-------|----------------------------------------|
| HEAD 1 | 3.68 / 4.81 | 1.16 / 1.47 | 2.74 / 3.36 | 406   | others 0.5% avg, 1.2% max; busy 49%    |
| lane 1 | 3.69 / 4.89 | 1.18 / 1.51 | 2.75 / 3.38 | 415   | others 0.5% avg, 1.2% max; busy 50%    |
| HEAD 2 | 3.71 / 4.78 | 1.13 / 1.45 | 2.73 / 3.38 | 406   | others 0.5% avg, 1.2% max; busy 46%    |
| lane 2 | 3.75 / 4.92 | 1.18 / 1.53 | 2.77 / 3.41 | 414   | others 0.5% avg, 1.2% max; busy 44%    |

Lane − HEAD, averaged over the two rounds:
- main work: +0.03 mean, +0.11 p95;
- render: +0.04 mean, +0.06 p95;
- GPU: +0.03 mean, +0.03 p95;
- +8-9 draws in this battle (the report's +19 was in its own scene).
- GC is flat: 4.7-4.8 KB a frame on both.

Main-thread work and the GPU are within run-to-run noise. The render-thread and p95 rises match the extra
prepass draws.

## Follow-ups

1. Heeled feet: get a nagi00_a repro (a Calm Lands battle on a developer save), then anchor the soles from the
   mesh's sole height in RetargetRig.Build, not from the ankle bone.
2. ClothSide residual: at 4/60 s steps the coupled-link scarf ends 0.26 off where the ×1 run ends. The cause is
   chain coupling, not time. Worth a look with the B469 wedding-dress-cloth lane.
3. Stand-in models (one mitten bone) keep the follow-the-hand fallback. They could get a curl on the single bone.
4. From the lane report:
   - bvyt11 (Tidus shorts, sphere glow) is not done.
   - The FFX-2 Yuna walking clip needs Yuna leading.
   - Model-detail clip mp4s are upside down.
5. Tooling: `xleft.sh run --headless` (tmc) ignores `--api glcore` without saying so. Make it refuse or warn.

## Owner check

B438 costume-cloth (Remastered look):
- Kimahri's mane and beard, close up: shaded, with no flat grey stripes. Check for a dark rim or halo against the
  walls or sky.
- Switch to Classic with F7: it should look as before.
- The FFX-2 or wedding outfits in battle at ×1 and ×4:
  - scarves, feathers and the skirt swing at game speed;
  - they stay on their own side of the legs;
  - they don't jump when the character turns;
  - hands grip the weapon, not flat.
- Heeled shoes may still sink or float a little (follow-up).
