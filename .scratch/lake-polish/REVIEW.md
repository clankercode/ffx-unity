land with follow-ups 1f525d48d

# Review: B559 lake-polish (independent review-and-fix)

Reviewed `ffxu-dev...813a83ad1` (FloraLake.cs, FloraLakeSurface.hlsl, FloraLakeTests.cs, Foliage README, dev-tools.md),
the REPORT and the page `~/served-html/ffxu/lake-polish/`. ffxu-dev (a80e0c8c7) was already merged into the branch.

## Findings

1. **Shader maths (FloraLakeSurface.hlsl, snow block): sound.**
   - No NaN and no negative `pow`. The powder lift divides by `max(sl, 1e-3)`. `pow(saturate(..), 40)` is only for
     the glint. The shade lerp is `saturate`d, and `result = saturate(result)` runs before output.
   - `rot` = (.8, -.6; .6, .8) is orthonormal (det 1). Applying it twice is still a rotation, so both drift octaves
     sit off the lattice axes.
   - No new derivative or mip seams. The only derivatives (`px` from ddx/ddy of world) are taken once, outside every
     branch. The new `LakeFloorPlace` call inside the `snowK` branch uses `SAMPLE_TEXTURE2D_LOD(.., 0)`, so it is
     safe in non-uniform flow. The sparkle branch has no gradient ops.
   - The snow block has no sine and no lattice gradient. Precision: plain `float` throughout, the drift frequencies
     (.009, .026 per unit) are low, so Vulkan/OpenGL behave the same.
   - Minor: the lift happens before the cool shade. Because of that, snow inside a shadow-map shadow keeps a little
     less contrast (a 50% sun drop gives about 43% after the lift). It reads fine in the maca00/maca03 frames, so I
     left it.
2. **Default (FloraLake.cs): correct.** With no flag, empty, unknown, NaN, `place` or `masks`, the strengths are
   `DefaultStrengths` (.6, .55, .65). `new` and `1,1,1` give B548's 1,1,1. Classic is untouched: LakeMap materials
   only exist when `FoliageRuntime` applies the lake for the Remastered look (line ~3997, `on && LakeOn`). The
   shader's own header says Classic never uses it, and the sweep was exact.
   - **Bug (fixed): `--flora-lake=classic` did not parse.** It fell through to the subtle default and drew the lake.
     REPORT and the brief both list it as an A/B value. Fixed in 1f525d48d with `FloraLake.IsOff` (`off` or
     `classic`, any case), used by `FoliageRuntime.LakeOn`, plus a test and a dev-tools line. `off` used to be an
     exact case-sensitive match; it now ignores case and whitespace too.
3. **Pictures (Read at 1:1 and 2x).**
   - maca00 road crop: B548 subtle's horizontal banding across the walk path is gone. What is left is the painted
     texture's own streak, the same as in Classic. The snow reads brighter and powdery, with no grey grain and no wet
     sheen.
   - maca02: the banks are whiter and softer, and the road ice is unchanged.
   - maca04 is under fog and looks almost the same as B548 subtle.
   - maca03 and maca05: the snow floors read as soft powder, the cool blue sits in the shade, and the sparkle is rare
     and small.
   - Nothing looks worse than B548 subtle anywhere, so I made no shader change.
4. **The test `TheSnowHasNoPeriodicRidges`: was too narrow (fixed in 673540a82).**
   - Its regex only caught B548's exact `LakeNoise(g + float2(n, 0))` shape. Offline I planted a z-only finite
     difference, a scalar offset, an offset on `dq`, `ddx`/`ddy`, and an unrotated `LakeNoise(xz * k)`. All of them
     passed.
   - The test now strips comments and refuses `sin/cos/sincos/tan` and every screen derivative.
   - It also requires every `LakeNoise` sample in the snow to use the rotated grid (`dq`/`rot`), and no two samples
     that differ only by an added offset (a finite difference).
   - Planted locally in Unity (not committed; shader restored, `git status` clean): B548's sine sastrugi and a
     rotated z-only grain normal. Both made the test fail (0/1). It passes on the lane's shader.
5. **Docs and cost.**
   - The README paragraph and the dev-tools flag text match the code; I added the `off`/`classic` line.
   - The cost table (x-left `--exclusive`): maca00 GPU 4.306→4.259 ms, maca02 4.562→4.512, main flat. That fits the
     snow doing fewer noise lookups: 5 LakeNoise before (phase, scour, 3 grain), 2 plus one LOD field sample now.
     I did not re-measure it; the shader is unchanged since the lane's run.

## Fixes (on lane/lake-polish)

- 673540a82: the ridge test checks the whole class of terms, not just B548's two. Planted sine and rotated grain both fail.
- 1f525d48d: `--flora-lake=classic` now leaves the game's surfaces, like `off`.

## Checks run

- `tools/unity.sh check`: FFXU compile ok (both fix commits).
- `tools/check-test-filter.py "FloraLake|FloraMacalania|Flora|AllocationWindowsRuleTests|UiOrderTests"`: ok (selects
  FloraLakeTests).
- `tools/unity.sh test EditMode` with that filter: 139/139 passed, 0 failed, 0 skipped, from the result XML.
- Planted-term runs of `TheSnowHasNoPeriodicRidges`: sine 0/1, rotated grain 0/1 (both failed, as they should).
- No sweep or picture re-run: the shader is unchanged, and the lane's sweep 7 15 27 was 3/3 exact on the same shader.
- `free -g` checked before each Unity job (waited until 10 GB was available). No players run, so no x-left folder to
  clean.

## Follow-ups

- (a) Optional look tweak: apply the cool shade before the powder lift, or let the lift follow `sun`, so snow keeps
  its full shadow-map contrast. Small, and needs a picture pass on maca00/03.
- (b) The ridge test reads the source; it is a guard against the known class, not a picture check. A pixel test would
  measure stripe energy across a fixed maca00 road crop (the lane's row-band metric: Classic 1.53, B548 2.12,
  polished 1.48). It could run in a release check.
- (c) The REPORT said `classic` worked; now it does. Lanes that took "Classic" pictures with `--flora-lake=classic`
  before 1f525d48d got the subtle lake, not Classic. This lane's page is not affected: its Classic frames come from
  the shots self-test's own Classic look (runs/lib.sh `shots`), not from the flag.
