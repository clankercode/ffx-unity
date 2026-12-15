land
reviewed head d25a72baa

# Independent review of B383 `summon-fx`

Merged `ffxu-dev` into `lane/summon-fx` (`f61eb9c34`), audited `ClassicEffect.shader`, `EffectRenderPasses.cs`, `EffectBlend.cs`, `EffectDrawView.AtOne.cs`, and the native `--bench-full-summons` ABI against `upstream/ffx-rust` and the game's own decompiled DXBC/WGSL shaders (`ffx-import effect --wgsl`), fixed three defects in separate commits with fail-first tests, measured live `EffectBlend` withhold counts on a normal battle and on Shiva/Anima summons, captured independent 4-way review shots across both APIs (Vulkan, OpenGLCore) and both looks (Classic, Remastered), and verified all checks and the `7 15 27` sweep.

## Audit Summary

1. **Shader forms, UV origin, and graphics APIs (`EffectRenderPasses.cs`, `ClassicEffect.shader`):**
   - Verified every `FrameBuffer` / `D3D11FrameBuffer` emitter in `upstream/ffx-rust` (`kedtt.rs`, `h4_m8.rs`, `m5b_pc.rs`, `small.rs`, `h4_m6.rs`) and dumped DXBC/WGSL via `ffx-import effect --wgsl`:
     - `_Form == 11` (`VSP_DTT_SPECIAL`, `vfxdttspecialshader.fx`): DXBC flips V `(u, 1 - v)` against D3D11 TopLeft `FrameBuffer` → y-up (`v = 0` visual bottom, `v = 1` visual top). Anchored delta with `vSign = copyBottomLeft ? +1 : -1` and direct fallback `if (!copyBottomLeft) uv.y = 1 - uv.y` are right on OpenGLCore and Vulkan intermediate RTs (`TextureUVOrigin.BottomLeft`). Fixed the `!copyBottomLeft` TopLeft `screenUv` conversion bug (Fix 1 below).
     - `_Form == 9` (`VSP_NOISE_BLUR`, `0x20000000`, `vfxnoiseblurshader.fx`): DXBC flips V `(u, 1 - v)`, matching `m5b_pc.rs::noise_blur` and `small.rs::update_0706_noise_render_data` (`v = (y + 1) / 2`, y-up). `if (!copyBottomLeft) uv.y = 1 - uv.y` matches. (Note: `vfxnoiseblurshaderadditive.fx` `0x08000000` does not flip V in DXBC because its real emitter `create_0706_acc_render_data_buffer` uses a file texture via `FFX_TEXTURE`, not `FrameBuffer`.)
     - `_Form == 10` (`VSP_SCREEN_FILTER`, `0x10000`, `vfxscreenfiltershader.fx`): DXBC samples `v2.xy` without V-flip → y-down. `if (copyBottomLeft) uv.y = 1 - uv.y` matches.
     - Model-segment `FrameBuffer` reflections (`h4_m8.rs` `0xd00`/`0x1a00`, `_Form == 0`, e.g. Shiva's ice shards `0x208` `vfxetnbledingshader.fx`): DXBC samples `v2.xy` without V-flip → direct authored y-down 16:9 UVs. Scaling around `(0.5, 0.5)` by `LayerScaleX/Y` and flipping when `copyBottomLeft` matches both Vulkan and OpenGLCore.
   - B186 heat shimmer (`FxReflectionsSelfTest`), B354 ground effects (`GroundEffectsTests`), B331 light flicker (`FlickerLightRuleTests`, `AlwaysAtOneTests`), and B23 screen passes (`ScreenPassesTests`) all pass.

2. **`_Form == 11` alpha clamp (`ClassicEffect.shader`):**
   - Verified `vfxdttspecialshader.fx` DXBC + `effects-draw.md`: D3D11 runs two complementary passes (`ADD(ONE, INV_SRC_ALPHA)` discarding `1 - 2*a < 0`, then `SUBTRACT(ONE, SRC_ALPHA)` for `2*a > 1`). Pass 0's `discard` was solely the mutual-exclusion partition between the two passes — no draw relied on it to hide pixels. For PS2 full opacity `0x80` (`128/255 = 0.50196`), `2*a - 1 = 0.00392`, so single-pass `saturate(i.c.a * 2.0)` matches Pass 1 to `< 1/255` without punching holes through Anima's shockwave.

3. **`EffectBlend` guard (`EffectBlend.cs`, `EffectDrawView.AtOne.cs`):**
   - `Group(in Draw)` short-circuits to `4` for quad batches (`Vertices % 4 == 0 && (IndexCount == 0 || Vertices * 3 == IndexCount * 2)`); `TrianglesScrambled` never runs on quad batches, performs zero allocations (`EffectAllocTests` passes with 0 B), and only runs once per 30 Hz game update on non-quad triangle meshes.
   - Live withhold counts (measured at 1.5× speed across 20 s windows, temporary probe reverted afterward):
     - **Normal effect-heavy boss battle** (`mcyt06` Seymour auto-battle, `magic_0084` Blizzara, `magic_0128` Shell/Protect): `matched=63,889`, `triChecked=3,133`, `triWithheld=34` (`0.053%` of matched, `1.09%` of triangle meshes; `pop=0, severe=1, mod=33`) — all 34 on a single `NoTexture:256/762:f2` trail mesh (still blended `74/108` updates); `0` false positives across all coherent spell/map meshes (`12800_19` 964/964, `NoTexture:96/96` 964/964, `magic_0084` 343/343, `magic_0128` 590/590).
     - **Shiva full summon** (`magic_0162`): `matched=209,104`, `triChecked=47,239`, `triWithheld=8,971` (`4.29%` of matched; `pop=1,093, severe=5,388, mod=2,490`) — exclusively on compacted backface-culled crystal streams (`13312_19`, `14272_19`, `14400_19`, `14976_19`) on ticks where culling shifted triangles, while coherent ticks of those same buffers stayed smoothly blended (`1,354`–`1,459` updates each) and Shiva's coherent `FrameBuffer:21/21:f208` reflection shards blended `440/440` (`0` withheld).
     - **Anima full summon** (`magic_0152`/`magic_0533`): `matched=173,629`, `triChecked=16,743`, `triWithheld=1,267` (`0.73%` of matched; `pop=140, severe=382, mod=745`) — `1,252` on Anima's compacted `FrameBuffer:768/768:f1000` DTT shockwave (`KeDttMdl`) and `15/537` on `15392_19:96/96`, with `0` false positives on all other `15,476` coherent triangle draws (`FrameBuffer:9/24` 8,348/8,348, etc.).

4. **Native `--bench-full-summons` flag & ABI (`battle.rs`, `game.rs`, `abi/core.rs`, `ffx_unity_core.h`, `FfxGame.cs`):**
   - Verified `SAVE_MENU` (`0x0113_079c`) bit `0x800` (bit 11 — note `REPORT.md` mistyped "bit 28", code and header correctly use `0x800`) writes only to in-memory `ArenaMem` on dev-save bench runs and never touches player saves.
   - ABI verified: `291` exported `ffxu_*` symbols in `libffx_unity_core.so` (`nm -D` confirms `ffxu_selfcheck_full_summons`), matching `native/include/ffx_unity_core.h`, `abi/core.rs`, `FfxGame.cs`, and `NativeExportsTests`. Tightened the native arg guard to require `--bench` alongside `--bench-full-summons` (Fix 3 below).

## Findings and Fixes

1. **`ClassicEffect.shader` TopLeft (`!copyBottomLeft`) `screenUv` mismatch (`b5d9e41a2` — `lane(summon-fx): flip screenUv for TopLeft FrameBuffer copies`):**
   - *Finding:* URP's `GetNormalizedScreenSpaceUV(i.p)` always outputs BottomLeft coordinates (`v = 1` visual top) via `TransformNormalizedScreenUV` / `_ScaleBiasRt`, even on TopLeft targets. In `_Form == 11`, `screenUv` was not flipped when `!copyBottomLeft` despite `vSign = -1.0` expecting TopLeft UV space; `_Form == 5`'s flat-ground scene copy had the same assumption.
   - *Fix:* Flip `screenUv.y = 1 - screenUv.y` when `!copyBottomLeft` in `_Form == 11` and flip `gUv.y` when `_ffx_fb_params.w < -0.5` in `_Form == 5`.
   - *Test (fail-first → pass):* `EffectsWireTests.FrameBufferTopLeftCopyFlipsNormalizedScreenSpaceUv` failed before fix (`unity-EditMode.X4JUnmot.xml`), passed after (`unity-EditMode.Lp0LiIZj.xml`).

2. **`EffectDrawView.AtOne.AppendBlend` skipped cross-fade `share` scaling on scrambled triangle draws (`3c251fbeb` — `lane(summon-fx): preserve AtOne cross-fade share on scrambled triangle draws`):**
   - *Finding:* `AppendBlend` executed `continue` inside `foreach (var src in b.Draws)` when `TrianglesScrambled` returned true, skipping the `share < 1` cross-fade colour scaling at the end of the loop and popping scrambled draws to 100% brightness/alpha during 0.2 s segment cross-fades.
   - *Fix:* Gate only the inner vertex-interpolation loop with `if (group <= 4 || !EffectBlend.TrianglesScrambled(...))` so `share` scaling always runs.
   - *Test (fail-first → pass):* `GameFramesTests.AtOneCrossFadeStillFadesScrambledTriangleMesh` failed before fix (`unity-EditMode.LVY5vqM9.xml`), passed after (`unity-EditMode.hSa1flkV.xml`).

3. **Native `full_summons_check_running` accepted `--bench-full-summons` standalone (`d25a72baa` — `lane(summon-fx): require --bench alongside --bench-full-summons`):**
   - *Finding:* `full_summons_check_running` only checked for `--bench-full-summons` without checking that an active `--bench` / `--bench=...` self-check run was running.
   - *Fix:* Require both `--bench` (or `--bench=...`) and `--bench-full-summons` in `battle.rs::full_summons_check_running`, and updated the comments in `abi/core.rs` and `ffx_unity_core.h`.
   - *Test (fail-first → pass):* `battle::tests::full_summons_flag_sets_save_menu_bit_without_clobbering_other_bits` failed on standalone `--bench-full-summons` before fix, passed after.

## Pictures Inspected

- **Lane shots (`.scratch/summon-fx/`):** Inspected `before-after-summary.jpg`, `shiva-after-gl-rem-face.jpg`, `shiva-after-vk-rem-600-1080.jpg`, `shiva-after-vk-cla-face.jpg`, `anima-after-vk-rem-emerge.jpg`, `anima-after-gl-rem-emerge.jpg`, `anima-after-vk-cla-emerge.jpg`, `anima-after-vk-rem-overview.jpg`, `anima-after-real-gl-overview.jpg`, `seymour-anima-spike-130.jpg`, `ixion-after-vk-rem.jpg`, `yojimbo-after-vk-rem.jpg`, `magus-after-vk-rem.jpg`, and `fx-refl-after.jpg`.
- **Independent review captures (`.scratch/summon-fx/review/`):**
  - `review-shiva-4way.jpg` (Vulkan Remastered/Classic on `x-boss`, OpenGLCore Remastered/Classic on `x-left`, `devsave=109`, `battle=41,0,0`, 1.5× speed): Shiva's face in the ice shards is upright and full-proportion in all 4 combinations, and the rising/shattering crystals have zero exploding spikes.
  - `review-anima-4way.jpg` (Vulkan Remastered/Classic on `x-boss`, OpenGLCore Remastered/Classic on `x-left`, `devsave=109`, `battle=41,0,0`, 1.5× speed): clean chain/pillar drop, cracked glowing floor, portal swirl, and emergence with intact shockwave and zero triangle spikes or alpha-discard holes in all 4 combinations.
  - `review-fx-refl-spells.jpg` (`FxReflectionsSelfTest --fx-refl-spells`, `devsave=53`, `battle=35,0,0`, Vulkan): Lulu's Water refraction (`18` `FrameBuffer` draws) against Iron Giant and Ifrit's idle flames/heat shimmer (`28` `FrameBuffer` draws) aligned in both 16:9 and 21:9, Classic and Remastered.
  - All live runs passed with `FFXU_LOG_SCAN=fail` (`0` exception/error lines).

## Checks (at reviewed head `d25a72baa`)

- `tools/native.sh clippy && tools/native.sh test && tools/native.sh build linux && tools/native.sh install-unity linux`: **PASS** (0 clippy warnings, 0 failures, `0 game-gated tests skipped (game folder present)`).
- `tools/unity.sh check`: **FFXU compile ok**.
- `tools/unity.sh test EditMode "Fx|Reflection|Mirror|Battle|Summon|Effect|GameFrames|GroundEffects|ScreenPass|Flicker|AtOne|NativeExports"` (`.scratch/unity-EditMode.wXsUjEQU.xml`): **572 passed, 0 failed, 4 skipped** (total 576).
- `tools/unity.sh build linux64`: **Succeeded (0 errors)**.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/summon-fx-review tools/xleft.sh --host x-left sweep 7 15 27`: **PASS**
  - `7: PASS, checkpoint matched=True, mean=9.301, 21.4 s`
  - `15: PASS, checkpoint matched=True, mean=6.897, 24.3 s`
  - `27: PASS, checkpoint matched=True, mean=6.681, 21.4 s`
  - `3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: 6.897 / 9.301 (0–255).`
- Privacy & cleanup: `python3 -I tools/check-privacy.py` clean; removed `/data/shared/ffxu-runs/summon-fx-review` on both `x-boss` (`760M`) and `x-left` (`994M`); removed raw fetched clip frame folders from `.scratch/xleft/` (kept only the 3 review contact sheets in `.scratch/summon-fx/review/`).

## Follow-ups

None blocking landing.
