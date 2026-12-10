review pyre-gpu: land with follow-ups
1396f237

# B210 pyre-gpu — independent review (Opus, high)

Reviewed `git diff ffxu-dev...HEAD` from 6a2df0df (REPORT daa6802a). The lane's three-pass split and baked textures hold
up; its look claim did not. With the lane's head, a 64-fly death differed from ffxu-dev by 0.34-0.41/255 mean, with
96-119k pixels over 4/255 and 5-7k over 16/255. Strands were stepped and moved, and the ribbon sides were cut. After
six fixes the look matches ffxu-dev to 1/255. On x-left the 64-fly death is 1.138 → 0.707 ms GPU, and zkrn03's GPU delta
is +0.342 → −0.010 ms.

## Findings and fixes (one commit each)

1. **Baked noise was not the hash noise** — 03f8c846.
   - The R8G8 bilinear texture quantised the 16-bit corners to 8 bits and used the hardware's ~8-bit lerp weights,
     not the quintic curve, so the filaments were stepped.
   - Now `R16G16_UNorm`, point-sampled, holding the exact 16-bit corners. The shader `LOAD_TEXTURE3D`s 8 corners and
     blends in float as before (FfxuPyreSmoke.shader:87-88). The wrap (x&127, y&15, z&127) covers every index the hash
     reaches (x −20..107, y −6..9, z 0..127).
   - The palette is now an 8192×1 half-float LUT; it was 4096 RGBA32 (PyreSmoke.cs:126). `_PyreTime` wraps at 1000 s,
     so every Pal argument stays inside the LUT's [−2, 66] range.
   - Tests: `BakedNoiseIsTheShadersIntegerHash` (PyreSmokeTests.cs:1418) and `BakedPaletteIsTheShadersPal` (:1436).
2. **Per-vertex fade/spread pows moved strands** — d2c29829. Both are per pixel again (shader:175, :181).
3. **New fe-weighted skips cut light** — 3aa35fe3.
   - The lane had: a `vis` gate in ValFbm2, a dropped dw3 term, halved strands on faint tails, and fe-weighted
     sheet/mote gates.
   - All are back to ffxu-dev's gates (`cut = 6.5, add = 5.5`, 4 strands; shader:201).
4. **Ribbon trim cut lit pixels** — 545aedda, then superseded by 33c94f06.
   - The lane's 0.74 cap and 0.012 cut-off cut light of up to ~15/255 at the sides; at share 0.2 it was lit to
     |across| 0.86 but trimmed at 0.74.
   - The first fix made the trim exact against `fade·edges ≥ 0.004`, using the neighbours on both sides.
   - Even when exact, narrowing a quad moves the strands: made/share interpolate differently inside each trapezoid, so
     704 px stayed over 16/255.
   - It saved nothing measurable (0.803 vs 0.756 ms with no trim). **33c94f06** builds ribbons at full width on both
     paths again, as on ffxu-dev (Jobs.cs:655, PyreSmoke.cs:1434).
   - Test: `RibbonsAreBuiltFullWidthOnBothPaths` (:1358), which checks |a.x| = b.w for every ribbon vertex, jobs and
     managed.
5. **Light-quad 29 px square cap ended the level streak with a hard edge** — ce93f581.
   - The quad now loses only height, at 36 px (`LightQuadYScale`, Jobs.cs:781). Every term past that is under 0.5/255.
   - Test: `LightQuadTrimKeepsTheStreakAndCutsOnlyDarkHeight` (:1401).
6. **Bake unmeasured; textures leaked over domain reloads** — 9d22f751.
   - The bake runs once, on first `Hook()`, timed and logged (PyreSmoke.cs:971). It took 3.3-8.1 ms over 9 runs, in the
     first death's frame only.
   - In the editor, `beforeAssemblyReload` `DestroyImmediate`s both textures (:977). There is no test: a domain reload
     can't be driven from EditMode.

Also: README brought up to date (33c94f06), and ffxu-dev merged at 1396f237 with no conflicts.

## Pictures

Taken on x-boss at 3440×1440 with `--no-game --fx-sandbox --fx-sandbox-smoke`, ×1. Base against base is exactly 0.

| picture | lane 6a2df0df vs base | final 1396f237 vs base |
|---|---|---|
| 64-fly death f150 | 0.342/255 mean; 96,284 px >4; 5,317 >16 | 0.001; max 2; 0 px >4 |
| 64-fly death f180 | 0.410; 119,352 >4; 7,013 >16 | 0.002; max 1; 0 >4 |
| hero close-up f120 | 0.061 | 0.000; max 1; 0 >4 |

- Files: `.scratch/pyre-gpu/review/look/fix3-d64-150-base-fix3-diffx60.png` and `fix3-hero-120-…png`
  (base | final | diff ×60). The diff is black.
- Paused: the sandbox clock is fixed-step, and the fx self-test's 123-129 paused frames show 0 clock drift.
- zkrn03 (devsave 96, `--selftest-field-pyreflies --fp-jobs-ab`):
  - PASS: 56 cards, 0 refused, 0 other draws hidden.
  - Jobs vs managed: counts and indices match; largest move 0.012 px.
  - `look/zk-base-vs-fix2.png` and `zk-crop.png`: no banding, repeat or seam.

## Cost

x-left, `--exclusive`, 1861×1024, Vulkan. GPU, main and render are mean / p95 in ms.

64-fly death (`--selftest-fx-pyreflies --devsave=7 --battle=3,0,0 --fx-fps=60 --fx-cost=1 --fx-cost-radius=30`):

| build | GPU cost | GPU with | main with | render with | GC B/frame |
|---|---|---|---|---|---|
| base (ffxu-dev) | 1.138 | 5.386 / 5.998 | 2.666 / 3.040 | 0.834 / 1.010 | 208 |
| lane 6a2df0df | 0.580 | 4.063 / 4.339 | 2.825 / 3.434 | 0.873 / 1.116 | ~210 |
| final, trim exact (fix2) | 0.803 | 4.300 / 4.540 | 2.660 / 3.173 | 0.856 / 1.042 | 218 |
| final, no trim (notrim) | 0.756 | 4.275 / 4.563 | 2.637 / 3.055 | 0.843 / 1.040 | 215 |
| **final 1396f237** | **0.707** | 4.319 / 4.785 | 2.776 / 3.496 | 0.879 / 1.220 | 208 (= without) |

- Every run, base included, "FAIL"s only the self-test's 0.5 ms budget line.
- The lane's 0.256 ms did not reproduce on its own player; I measured 0.580.

zkrn03, Remastered minus mean(Classic) (`--selftest-field-pyreflies --fp-rooms=96 --fp-cost=12`, both PASS):

| | GPU delta | GPU p95 Rem | main delta | render delta | GC |
|---|---|---|---|---|---|
| base | +0.342 | 2.593 | +0.411 | +0.119 | flat (~168 B) |
| final | −0.010 | 2.002 | +0.360 | +0.114 | flat (~169 B) |

## Checks

- `tools/unity.sh check`: FFXU compile ok.
- `tools/unity.sh test EditMode "Pyre|PyreSmoke|IntroPyreflies|FieldPyrefly|Effect"`: 149 total, 145 passed,
  0 failed, 4 skipped. The skips are the existing `ScreenOverlayBlendsInGamma` cases. 4 tests are new.
- `tools/xleft.sh sweep 7 15 27`: 3/3 PASS, 3 exact map/update matches, median / worst 6.893 / 9.220.
- GLCore (`--api glcore`, x-left): fx-pyreflies PASS, 0 errors.
- Vulkan: every run above.
- IL2CPP: not built. The change is shader plus plain C#; there is no reflection or generic virtual. Release 0xx's
  production IL2CPP build covers it.
- Pass order: passes 0, 1, 2 are drawn as submesh 0/1/2 → pass 0/1/2 in one RenderGraph pass (PyreSmoke.cs Draw).
  `SubMeshesPartition…` covers both paths.
- Missing shader: `Available` returns false, so `Hook()` and the bake never run and deaths keep the game's effect.
- Classic, and Smoke off: the registry never asks PyreSmoke, so nothing is baked or drawn. `Hook()` is the only place
  textures are made.
- 20 battles: the textures are static and built once (an early return when both exist), so they can't leak.
  Mesh and material are per instance, as on ffxu-dev.

## Owner check

> Pyreflies (Remastered, Smoke): kill a big fiend, e.g. the Ochu, and watch a field room with many pyreflies
> (Zanarkand). The smoke should look exactly as it did before, the deaths should feel no slower, and the first
> death of a run should not hitch.

## Follow-ups

- The lane's further ribbon savings (trim, faint-tail strand halving, fe-weighted skips) cost visible look. A future
  saving should be judged against picture diffs over 4/255, not a mean.
- The 64-fly death is still 0.71 ms against the self-test's 0.5 ms budget. The next win is probably fewer
  per-pixel ValNoise2 calls in FragSmoke, with an exact-look check.
- Possibly move the bake to a worker or the boot. 3-8 ms in the first death's frame is small but nonzero.
- IL2CPP player run of the fx self-test at the next production build.
