land
reviewed head a9b30fb95

# Independent review of B354 ground-effects

Merged `ffxu-dev` into `lane/ground-effects` (`ce0dc9563`), audited the native RWTT hook/ABI, all new shader forms (Forms 5–11) against the game's own decompiled DXBC/WGSL (`vfxshader_fx.txt` via `ffx-import effect`), RWTT target lifecycle/camera math/render-settings matrix, Z-clear depth isolation, and live Vulkan + OpenGL Core output across both GPUs (`x-left` and `x-boss`). Fixed five real defects found during code audit and live visual inspection, each in its own commit with a fail-first EditMode test.

## Audit summary

- **Native RWTT hook & ABI (`native/ffx-unity-core/src/rwtt.rs`, `abi/fx.rs`, `game.rs`, `lib.rs`, `include/ffx_unity_fx.h`, `tests/smoke.c`, `Interop/FfxGame.Fx.cs`):** Verified read-only post-observer hook on `PhyreScene_setEnableRenderWorldToTexture` (`0x0066_d000`) — never mutates game call or memory. Struct offsets (`+0xfaf4` map code, `+0xfc00` enable flag, `+0xfc04` 16-float matrix, `+0xfc44/+0xfc4c/+0xfc54/+0xfc5c` ortho bounds) match `upstream/ffx-rust` (`h3_glue63.rs`, `h3_glue15.rs`). Mutex-guarded generation/state handling is race-free; 96-byte `"RWTT"` wire record matches C header and C# `RwttState.Decode`. `RwttCamera.Build` matches `h3_glue63.rs::build_camera` (including `0x0c04`/`0x0b48` swap and `10x` scale) in Unity's X-mirrored space.
- **Shader forms & ordinary-effect regression check:** Dumped DXBC/WGSL and pass states for `vfxshader_fx.txt` and all 16 special/NClip/ETN shaders. Confirmed all 44 ordinary `ShaderFlags` rows classify identically to `ffxu-dev`. Verified `VSP_ENABLE_NCLIP` (`0x8000`) -> `CullMode.Back` is mathematically right under X-mirror + triangle winding reversal (`AppendPrimitives` swaps `(b, c)`), matching `ClassicMaterials.StateOf`; fixed the misleading comment. Confirmed `ClassicPost.BeginPass` always renders gamma `R8G8B8A8_UNorm` (`_camera.allowHDR = false`), matching `RwttTarget`.

## Findings and fixes

1. **RWTT target & material lifecycle leaks / stale re-render (`b4dbbde75` — `lane(ground-effects): release RWTT target on lifecycle transitions`):**
   - *Finding:* `RwttTarget.Reset()` kept the 512x512 `RTHandle` allocated until quit and did not clear `_state.Enabled`/`Generation`, allowing `NeedsRwttRender` to spuriously re-trigger `RwttPass` on later room transitions after any RWTT move. Battle end, look switch, resolution/render-scale change, and RWTT deactivation also failed to release the target and cached `"RWTT"` materials.
   - *Fix:* Added `RwttTarget.Release(bool clearState)` + `ActiveInCapture` guard in `NeedsRender`, wired `EffectDrawView.ReleaseRwtt` on battle end, room change, restore clear, look switch, resolution/render-scale change, and RWTT deactivation, and cleared cached `"RWTT"` materials on release.
   - *Test (fail-first -> pass):* `GroundEffectsTests.RwttTargetReleasesRenderTextureOnReset` failed in `.scratch/unity-EditMode.VYIlmz5y.xml`, passed in `.scratch/unity-EditMode.yz5RuXOd.xml`.

2. **Z-clear depth draws polluted `activeDepthTexture` for later passes (`2a35f9be0` — `lane(ground-effects): isolate Z-clear draws on a scratch depth copy`):**
   - *Finding:* `VfxPersZClearShader` (`0x10000000`) and `VfxZClearShader` (`0x40000000`) wrote far-plane depth directly into `resources.activeDepthTexture` in `PassMain` (`AfterRenderingTransparents`), wiping scene depth for downstream passes (`FireReplacement`, `FallingWaterRuntime`, `PyreSmoke` at `+1`, and `BattleTargetOutline` at `BeforeRenderingPostProcessing + 3`).
   - *Fix:* Tracked `HasDepthClear[pass]` in `EffectDrawView` and isolated passes containing Z-clear draws on a per-pass scratch depth copy in `EffectRenderPasses.GeometryPass` (zero cost on ordinary frames without Z-clears).
   - *Test (fail-first -> pass):* `GroundEffectsTests.GeometryPassIsolatesDepthClearFromActiveSceneDepth` failed in `.scratch/unity-EditMode.PAqYYxi0.xml`, passed in `.scratch/unity-EditMode.I1h7qhnS.xml`.

3. **DXBC/WGSL mismatches in `VfxDttSpecialShader`, `VfxNoiseBlurShaderAdditive`, `VfxETNBleding*` alpha clip, and 21:9 clip-space UVs (`5b1ad6886` — `lane(ground-effects): match DXBC for DttSpecial, NoiseBlurAdd, ETN clip and 21:9`):**
   - *Finding:*
     - `VfxDttSpecialShader` (`0x1000`, Form 11) is used live with `FrameBuffer` (Lulu Water `magic_0076`, Ifrit idle flames `magic_0596`, Anima dismiss). The implementer's code skipped `DttSpecialForm` whenever `framebuffer` was true, returned before reading blend state (`ONE / INV_SRC_ALPHA`), and output un-premultiplied half-alpha (`t.rgb * i.c.rgb, i.c.a`) instead of DXBC's `a = 2*vc.a; if (1 - a < 0) discard; rgb = t.rgb * vc.rgb * (2*a)`.
     - `VfxNoiseBlurShaderAdditive` (`0x08000000`) was omitted from the `framebuffer` additive-blend guard and null-blends fallback.
     - `VfxETNBleding*` alpha-clip thresholds regressed against DXBC: `0x248` and `0x20248` clip at `0.01` (not `0.003`), `0x208` clips at `0.003`, and `0x8248`/`0x249` have no discard.
     - Clip-space Forms 7/9/10 flipped Y using `UNITY_UV_STARTS_AT_TOP` instead of `p.y * _ProjectionParams.x`, Form 9/10 applied 16:9 `scale` on 21:9, and Form 5 under `FFX_AFTER_POST` converted already-linear `_ffx_effect_copy` pixels with `SRGBToLinear`.
   - *Fix:* Matched all five behaviors to `vfxshader_fx.txt` DXBC/WGSL in `EffectDrawView.cs` and `ClassicEffect.shader`, and corrected the `VSP_ENABLE_NCLIP` comment.
   - *Test (fail-first -> pass):* `GroundEffectsTests.DttSpecialNoiseBlurAddEtnAlphaClipAndClipSpaceMatchGameShaders` failed in `.scratch/unity-EditMode.c1wq4A4T.xml`, passed in `.scratch/unity-EditMode.zDa18eDt.xml`.

4. **Vulkan MSAA 4x depth-copy failure (`b55ca56dd` — `lane(ground-effects): copy scratch depth via raster pass for MSAA 4x`):**
   - *Finding:* Live inspection of `--aa=msaa4 --size 1680x720` (`real-msaa4-21x9`) caught that `AddUnsafePass` + `CommandBuffer.CopyTexture` on a 4x MSAA `activeDepthTexture` failed silently on Vulkan, leaving scratch depth empty so underground ground slabs and shockwaves drew through the battlefield floor and produced a visible rectangular floor-collar seam (`outL=(73,90,110)` vs `collar=(50,72,96)`).
   - *Fix:* Replaced `AddUnsafePass` + `CopyTexture` with a `RasterRenderPass` (`CopyDepth` pass 4 in `ClassicScreenEffects.shader`, `SV_Depth` + `LOAD_TEXTURE2D_X`) matching URP's `CopyDepthPass` so Vulkan hardware depth resolve populates the MSAA scratch depth cleanly. Verified live on `v2-msaa4-21x9` (`outL=(49,71,95)` vs `collar=(50,72,96)`, zero sunken slabs, seamless collar) and OpenGL Core (`v2-rem-gl`).
   - *Test (fail-first -> pass):* `GroundEffectsTests.CopyDepthUsesRasterPassInsteadOfUnsafeCopyTexture` failed in `.scratch/unity-EditMode.hgYLvE7E.xml`, passed in `.scratch/unity-EditMode.4qXKGPv6.xml`.

5. **Post-Leaping-Swing Vulkan RADV DCC 8x8 rainbow tile corruption (`a9b30fb95` — `lane(ground-effects): clear global _ffx_effect_copy after effect passes`):**
   - *Finding:* Live 560–700 frame captures on both `x-boss` (Radeon 8060S) and `x-left` (Radeon) revealed neon 8x8 RADV DCC blocks on every high-contrast edge starting on the exact frame `magic_0272` finished (`NeedsCopy[PassMain]` transitioning `true -> false`) in every 1x 100%-scale Vulkan mode (`Classic`, `--aa=off`, `--aa=fxaa`, `--aa=smaa`, 16:9 and 21:9). Root cause: `ClassicEffect.shader`'s Form 5 references `_ffx_effect_copy` outside `#if FFX_FRAME_BUFFER`, placing `_ffx_effect_copy` in every compiled `ClassicEffect` Vulkan descriptor set. Because `GeometryPass` (and `ScreenPass`) never cleared the global `_ffx_effect_copy` after drawing, the transient RenderGraph `TextureHandle` lingered into later frames where RenderGraph recycled the same 1x `R8G8B8A8_UNorm` texture as `activeColorTexture`, creating a Vulkan read-write feedback hazard on the active color attachment.
   - *Fix:* Reset `_ffx_effect_copy` to `graph.defaultResources.blackTexture` right after `DrawPass` in `GeometryPass` (whenever `p.Copy.IsValid()`) and after drawing in `ScreenPass`. Verified live: `0` neon-block frames across all 700 frames of `v6-smaa-700` and `v6-cla-700` on `x-boss` and 600 frames of `v6-smaa-21x9-xleft` on `x-left`.
   - *Test (fail-first -> pass):* `GroundEffectsTests.EffectPassesClearGlobalEffectCopyAfterDrawing` failed in `.scratch/unity-EditMode.MdHVjHR0.xml`, passed in `.scratch/unity-EditMode.AELiMqcV.xml`.

## Checks (at reviewed head `a9b30fb95`)

- **Native:** `tools/native.sh clippy && tools/native.sh test linux`: **PASS** (0 clippy warnings, 0 failures, `0 game-gated tests skipped (game folder present)`).
- **Unity compile & EditMode:**
  - `tools/unity.sh check`: **FFXU compile ok**.
  - `tools/unity.sh test EditMode "Effect|Battle|Fire|Summon|GroundEffects|OffscreenStage|Water|Shader"` (`.scratch/unity-EditMode.AELiMqcV.xml`): **589 passed, 0 failed, 0 inconclusive, 4 skipped** (total 593; includes all 13 `GroundEffectsTests`).
- **Live visual checks (`FFXU_LOG_SCAN=fail`, 0 exceptions on every run, all frames inspected upright):**
  - **Leaping Swing (`--devsave=109 --battle=77,0,3`, `sins02_03`, `magic_0272`):**
    - Remastered Vulkan (`rem-vk`, `v6-smaa-700`, `v6-smaa-21x9-xleft`): textured blue floor slabs rising/settling cleanly, seamless collar, 0 grey sheet, 0 neon blocks across 700 frames on both `x-boss` and `x-left`.
    - Classic Vulkan (`cla-vk-b`, `v6-cla-700`): matching textured blue slabs, seamless collar, 0 neon blocks across 700 frames.
    - Remastered & Classic OpenGL Core (`--api glcore`: `rem-gl`, `cla-gl`, `v2-rem-gl`, `v2-gl-600`): identical rising blue slabs and seamless collar, 0 errors, 0 neon blocks through 600 frames.
    - Render-settings matrix: `--aa=msaa4 --size 1680x720` (`v2-msaa4-21x9`, `v5-msaa4-21x9`: seamless floor collar, clean 21:9 slabs, 0 sunken-slab artifacts, 0 neon blocks); `--render-scale=0.5 --upscaler=fsr1 --aa=smaa` (`rs50-fsr1-smaa-c`: clean slabs, 0 neon blocks); `--aa=msaa2` (`v2-msaa2-600`: 0 neon blocks).
  - **Iron Giant shatter (`--devsave=53 --battle=35,0,0`, `kami03_00`, `VSP_GRAY_SCALE` `0x4000`, `ig-vk`):** crisp textured greyscaled stone-armor shards shattering in 3D behind Auron's flaming sword (no flat white silhouette).
  - **Ordinary battle with magic and summon (`--devsave=53 --battle=35,0,0 --selftest-fx-reflections --fx-refl-spells`, `fx-refl-final`):** **PASS** (0 exceptions); inspected Lulu's Water (`magic_0076`, 14 `FrameBuffer` draws using `VfxDttSpecialShader` `0x1000`) and Ifrit summon (`magic_0596`, 32 `FrameBuffer` draws) — clean heat/water refraction, flames, shadows, and HUD.
- **GPU cost (`--exclusive` windowed on `x-left`, `1861x1024`, Remastered, Vulkan):**
  - With ground move (`sins02_03` Leaping Swing, `20261215-053704-968215.log`; baseline from `REPORT.md` `20261215-001623-1463811.log` was `247.4 fps, p99 6.60 ms; work 3.74/5.39/6.30 ms, render 0.87/1.27/1.52 ms, gpu 2.75/3.54/3.76 ms`):
    - `GPU during the run: others 6.1% on average, 50.2% at most (05:37:26 FFXUnity.x86_64:49.4,gnome-shell:0.8), over 9 samples; GPU busy 44% on average; shader clock 800-1890 MHz, memory clock 100-875 MHz; box CPU busy 25% on average, 31% at most` (single final-second sample caught our exiting player; prior quiet exclusive run `20261215-030048-1810701.log` had `others 0.5% avg / 1.2% max` and `245.4 fps; work 3.77/5.35/6.38 ms, render 0.87/1.29/1.60, gpu 2.77/3.81/4.14`).
    - `ffx bench: PASS (247.2 fps, p99 6.54 ms; work 3.75/5.34/6.21 ms, render 0.87/1.24/1.57, gpu 2.73/3.53/3.89 (mean/p95/p99); 310 draws, 5.9 KB GC a frame) 1861x1024 remastered` — flat vs baseline (`+0.01 ms` work mean / `-0.05 ms` p95, `0.00 ms` render mean, `-0.02 ms` GPU mean).
  - Idle battle without ground move (`--devsave=7 --battle=3,0,0`, `20261215-053731-976635.log`):
    - `GPU during the run: others 0.5% on average, 1.3% at most (05:37:37 gnome-shell:1.3), over 9 samples; GPU busy 49% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 21% on average, 26% at most`
    - `ffx bench: PASS (268.3 fps, p99 4.69 ms; work 3.30/3.92/4.34 ms, render 1.15/1.42/1.53, gpu 2.59/3.77/3.79 (mean/p95/p99); 449 draws, 1.0 KB GC a frame) 1861x1024 remastered` — flat, zero RWTT allocation or FFI polling.
- **Developer-save sweep (`tools/xleft.sh --host x-left sweep 7 15 27` at `a9b30fb95`):**
  - `7: PASS, checkpoint matched=True, mean=9.224, 18.3 s`
  - `15: PASS, checkpoint matched=True, mean=6.891, 21.6 s`
  - `27: PASS, checkpoint matched=True, mean=6.681, 18.9 s`
  - `3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: 6.891 / 9.224 (0–255).`
- **Box cleanup:** Cleaned `/data/shared/ffxu-runs/ground-effects-review` on both `x-left` and `x-boss` (`clean --all`).

## Follow-ups

None blocking landing.

## Owner check

In battle on `sins02_a` (Remastered or Classic, Vulkan or OpenGL Core, including 21:9 / MSAA 4x / 50% render scale + FSR1), let Gemini use Leaping Swing or Double Reaper and play through the turns after it finishes — the floor lifts into textured blue ground slabs with a seamless collar, no grey polygon, and no edge artifacts after the move ends; also kill an Iron Giant (or petrified fiend) to confirm textured greyscale shattering shards, and cast Water / summon Ifrit to confirm ordinary magic and summons are unchanged.
