land with follow-ups
reviewed head 12564ea61

## Verdict & Summary
Reviewed lane B324 (`cid-tears`, implementer head `3df5ee3f0`, report `b027e9be8`) against `upstream/ffx-rust` (`h3b_glue6.rs`, `h3_glue43.rs`, `ffx-graphic/src/util.rs`, `ffx-chara/src/texanim.rs`, `m5r_n.rs`), all 220 `PhyreChrLitShader.fx#*` variants in the game archive, native safety, cost/allocs/variants, and live runs on `x-left`. Fixed all functional, bounds, shader-variant, and SRP-batcher findings, merged `ffxu-dev` (`421348c11`), and verified native, EditMode, live visuals, exclusive cost benchmarks, and `sweep 7 15 27`.

## Findings & Fixes
1. **Live `ShaderParamBuffer` vs `target` history + `CHR_TEXTURE_ANIMATION_UV` misinterpretation (fixed in `bddcf6268`)**:
   - Disassembly of all 220 `PhyreChrLitShader` variants showed all 42 `CHR_TEXTURE_ANIMATION`-only variants (`AnimTranslate_GAME1..6`/`AnimScale_GAME1..6`) and all 17 `CHR_TEXTURE_ANIMATION` + `CHR_TEXTURE_ANIMATION_UV` variants (`AnimTranslate_MAYA1..6`/`AnimScale_MAYA1..6`) run the exact same 6-layer composite loop (`p = (uv - T) / S`, `0.001 <= p <= 0.999`, `lerp(c, s, mask * layer)`). `CHR_TEXTURE_ANIMATION_UV` (`params + 0x70`) is Maya baked eye-rect mode, not vertical UV wrap.
   - Conversely, scrolling UV mode (`TextureAnimationManager_setMaterialUV_006b33c0`, mode 3) writes 2 layers (`(u', v')` and `(u', v' - 1.0)` at scale `1.02`) directly into `PMaterial`'s `ShaderParamBuffer` without populating `target`, and `graphicCharacterClearSummonLayers_0063dad0` clears `layer1..6 = 0.0` directly in `ShaderParamBuffer`.
   - Fixed `native/ffx-unity-core/src/char_texanim.rs` to read all 6 layers directly from each `PMaterial`'s live `ShaderParamBuffer` (with `mesh < mesh_count`, `mat < mat_count`, and parameter offset/size bounds checks plus reusable scratch buffers for zero steady-state allocations), and unified `ClassicSurface.hlsl` to the exact 6-layer loop (removing the spurious vertical-wrap duplication on Maya PCs).
2. **Shader variant doubling & SRP Batcher hygiene (fixed in `bddcf6268`)**:
   - Changed `#pragma multi_compile_local _ FFX_CHAR_CTA` to `#pragma multi_compile_local_fragment _ FFX_CHAR_CTA` in `ClassicCharacter.shader` and `ClassicCloth.shader` (no duplicate vertex variants; compiled `UniversalForward` variant count verified from build log: 8 per API glcore/vulkan on both shaders, +4 fragment variants each, 0 added to DepthOnly/FadeDepth/DepthNormals/ShadowCaster/TargetMask/TargetId).
   - Restricted `CharacterTextureAnimations.ClearInstance`/`ClearSubmesh` to CTA submeshes on renderers that already have a `MaterialPropertyBlock` (preserving SRP batching on body/cloth/hair submeshes), replaced packed `_readKey` with exact `(_readDecoded, _readUpdate)`, and guarded `FfxGame.CharTextureAnimationsInto` against null handle / missing entry point.
   - Added native unit tests (6-layer overlay, `SetMaterialUV` 2-layer scroll with empty `target`, MAYA UV + `clearSummonLayers`, mesh bounds + 4-update ring buffer) and EditMode tests (6-layer + scene-end clear without creating MPBs on non-CTA renderers, plus `AllocCounter` 0 B/frame steady-state verification).
3. **Self-test benchmark & multi-character shot support (`a042287e0`)**:
   - Added uncapped frame-work/render/GPU/`AllocCounter` benchmark mode (`--char-texanim-bench-sec`) and `--char-texanim-shot-model` close-up capture to `CharTexAnimSelfTest.cs`.
4. **Merged `ffxu-dev` (`60682432b`, `12564ea61`)**:
   - Took `PoseSelfTest` retap-guard fix and `B326 zombie-pulse` (`_FfxuActorTint` / `ActorStoneLook`), resolving adjacent-line conflicts cleanly in `ClassicSurface.hlsl`, `ClassicCharacter.shader`, `ClassicCloth.shader`, and `StateView3D.cs`.
5. **Minor report correction (no code impact)**:
   - `REPORT.md` line 17 labelled `c006` as Rikku; `c006` is Lulu and `c007` is Rikku. Census verified all 20 of 427 models without `Mat_CTA` targets genuinely have empty `m_texAnimID` on every material, matching `TextureAnimationManager_addAnimatedMaterials`.

## Cost & Allocations (x-left, Vulkan windowed, `--exclusive`, 8.0 s uncapped, build `a042287e0`)
- **`bsil00` (devsave 7, 12 models, 6 active CTA slots)**:
  - CTA ON: `mainWork mean=2.429 ms p95=4.083 ms`, `render mean=1.068 ms p95=1.460 ms`, `gpu mean=2.901 ms p95=4.064 ms`, `gap mean=4.036 ms p95=5.426 ms`, process alloc `260.3 B/frame` (`GPU during the run: others 0.6% on average, 1.2% at most, over 6 samples; GPU busy 41% on average; shader clock 805-1980 MHz, memory clock 100-875 MHz; box CPU busy 22% on average, 37% at most`).
  - CTA OFF (`--no-char-texanim`): `mainWork mean=2.437 ms p95=4.176 ms`, `render mean=1.051 ms p95=1.461 ms`, `gpu mean=2.897 ms p95=4.082 ms`, `gap mean=4.029 ms p95=5.459 ms`, process alloc `361.6 B/frame` (`GPU during the run: others 0.5% on average, 1.1% at most, over 6 samples; GPU busy 43% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 22% on average, 31% at most`).
  - Delta (ON − OFF): `mainWork -0.008 ms`, `render +0.017 ms`, `gpu +0.004 ms` (within noise).
- **`hiku08` (save 470, 8 active CTA slots)**:
  - CTA ON: `mainWork mean=2.359 ms p95=4.033 ms`, `render mean=0.827 ms p95=1.105 ms`, `gpu mean=2.533 ms p95=3.828 ms`, `gap mean=3.567 ms p95=4.905 ms`, process alloc `539.6 B/frame` (`GPU during the run: others 0.6% on average, 1.2% at most, over 22 samples; GPU busy 31% on average; shader clock 800-2010 MHz, memory clock 100-875 MHz; box CPU busy 17% on average, 28% at most`).
  - CTA OFF (`--no-char-texanim`): `mainWork mean=2.344 ms p95=3.972 ms`, `render mean=0.830 ms p95=1.107 ms`, `gpu mean=2.512 ms p95=3.796 ms`, `gap mean=3.553 ms p95=4.826 ms`, process alloc `701.0 B/frame` (`GPU during the run: others 0.6% on average, 1.1% at most, over 22 samples; GPU busy 32% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 17% on average, 28% at most`).
  - Delta (ON − OFF): `mainWork +0.015 ms` (`+0.061 ms` p95), `render -0.003 ms`, `gpu +0.021 ms` (`+0.032 ms` p95).
- **Managed allocations**: `SteadyStateParseAndApplyAllocatesZeroManagedBytes` confirms `0 B` allocated over 64 steady-state `Parse`+`Apply` frames (`AllocCounter`).

## Checks & Pictures Verified
- Native: `tools/native.sh clippy` (clean), `tools/native.sh test linux` (all pass at `bddcf6268`, 0 game-gated skipped), `tools/native.sh test linux texanim` at `12564ea61` (4+8 pass, 0 skipped), `build linux` + `install-unity linux` at `12564ea61` (`nm -D` verified `ffxu_char_texture_animations`).
- Unity at `12564ea61`: `tools/unity.sh check` (`FFXU compile ok`); `tools/unity.sh test EditMode "CharacterTextureAnimation|TextureAnimation|HdFace|ModelDetail|ClassicMaterial|CharacterPose|Petrify|PartyPicker|Portrait|SelfTestRetapGuard"` 205 passed, 0 failed, 3 skipped.
- Sweep at `a042287e0` (`x-left`): `sweep 7 15 27` 3/3 PASS exact (`7: 9.263`, `15: 6.889`, `27: 6.68`; median `6.889`, worst `9.263`).
- Pictures inspected directly (`.scratch/cid-tears/review-shots/`):
  - Cid `n257` crying (`hiku08`, save 470, 2×): before `cid-rev-before-main-closeup-remastered-f3582.png` (flat eyes/brows) vs after `cid-rev-after-crycam-closeup-remastered-f3573.png`, `cid-rev-after-crycam-closeup-classic-f3573.png`, `cid-rev-after-crycam-remastered-f3573.png` (furrowed brows & watery eyes in both looks, 118 transitions, `tex=[0,1,8,9]`).
  - Rikku `c007` blinking (`hiku08`, MAYA UV `tex=1`): `c007-rev-after-tex1-closeup-remastered-f113.png`, `c007-rev-after-tex1-closeup-classic-f113.png` (clean closed eyelids in both looks; hair & goggles intact).
  - Tidus `c001` (`bsil00`, devsave 7, MAYA UV): `c001-rev-bsil00-tex0-closeup-remastered-f21.png`, `c001-rev-bsil00-tex0-closeup-classic-f21.png` (clean face/hair/cloth in both looks; `c001` + 5 NPCs `n172..n176` observed transitioning).
- Cleanup: deleted save 470 copy and ran `clean --all` on both `x-left` and `x-boss`; removed temporary `.scratch/xleft`, `.scratch/sweep`, and Unity logs. Left `.scratch/cid-tears/review-shots/` (8 cited PNGs) alongside implementer's `.scratch/cid-tears/shots/`.

## Follow-ups (non-blocking)
- **HD field swaps (`c00x -> c10x`) & FFX-2 outfit swaps (`c002/c007 -> x2_*`)**: skipped intentionally because visual UVs differ from the FFX `gameModel` (`c10x` has no `Mat_CTA` and continues to use B116 `ProceduralBlink` for 3D eyelid blinking, but non-blink `c00x` texture expressions do not drive `c10x` facial bones, and standard `x2_*` swaps do not map FFX `Mat_CTA` eye frames). No regression vs before B324.
- **OpenGL Core (`--api glcore`) benchmark**: Vulkan cost delta was negligible (~15–21 µs) and both APIs compiled identical 8-variant `UniversalForward` shaders, so glcore was not separately timed.
