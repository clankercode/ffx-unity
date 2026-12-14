ready 3b53fdfb0

# B354 ground-effects: RWTT ground shatter and special VFX shader class fix

## Root cause

Reproduced on developer save 109 (`--devsave=109 --battle=77,0,3`, `sins02_03`, Gemini A/B, speed 2x) in both Remastered and Classic looks. Leaping Swing (`magic_0272`) and Double Reaper (`magic_0273`) both showed the exact giant flat grey polygon covering the battlefield floor reported by the owner (`2026-12-14_2233_sins02_a`).

Inspecting the captured FXDR draw stream and all 60 VFX shaders in `vfxshader_fx.txt` (via `ffx-import effect` and decompiled DXBC/WGSL) exposed four interacting defects affecting an entire class of battle VFX:

1. **Special VSP shaders without bit `0x8` (`VSP_ENABLE_TEXTURE`) were downgraded to untextured flat polygons (`Form = 3`):**
   `EffectDrawView.LookOf` decided `textured = (flags & 8) != 0 || video`. In `vfxshader_fx.txt`, exclusive special VSP shaders omit bit `0x8` even though their pixel shaders sample `TextureSampler` / `CCTexture` / `RWTT` / `D3D11FrameBuffer`:
   - `0x80000000` (`VSP_GROUND_SPECIAL` -> `VfxGroundSpecialShader`): draws the cracked ground collar around Leaping Swing / Double Reaper / Hellfire / Earthquake / Heave, sampling `"RWTT"` where `|worldY| > 0.1` and the scene color buffer (`CCTexture`) where `|worldY| <= 0.1`. Because bit `0x8` was absent, `LookOf` drew it as untextured `Form = 3` with vertex color `0.5, 0.5, 0.5`, creating the giant solid grey floor sheet.
   - `0x00004000` (`VSP_GRAY_SCALE` -> `VfxGrayScaleShader`): used by `createGT3MeshBreakRenderDataBuffer` for every petrify/shatter break mesh in the game (caught live on Iron Giant `kami03_00`, `m181`, 10,488 vertices covering 51.5% of the screen). Because bit `0x8` was absent, Iron Giant's shatter rendered as a solid flat white untextured silhouette.
   - `0x20000000` (`VSP_NOISE_BLUR`), `0x08000000` (`VSP_NOISE_BLUR_ADDITIVE`), `0x00010000` (`VSP_SCREEN_FILTER`), `0x00001000` (`VSP_DTT_SPECIAL`): clip-space / DTT screen-effect shaders that also sample textures (`D3D11FrameBuffer`, `FrameBuffer`, or file textures) without bit `0x8`.
2. **Depth-only Z-clear passes (`0x10000000` `VSP_PERS_Z_BUF_CLEAR`, `0x40000000` `VSP_Z_BUF_CLEAR`) were dropped:**
   `EffectDrawView.Build` skipped `state.Mask == 0`, and `LookOf` did not set `ZTest Always`, `ZWrite On`, `ColorMask 0`, or far-plane / clip-space depth output (`UNITY_REVERSED_Z`), dropping crater floor depth clears (`draw 9..10` in Leaping Swing).
3. **`"RWTT"` (Render World To Texture) and `"D3D11FrameBuffer"` had no runtime render target / screen-copy path:**
   Because FFXU skips the game's own 3D world renderer, `PostProcessManager_renderHDAO` (`0x0066_b560`, actually the RWTT top-down floor snapshot triggered by `movie_disp2` -> `PhyreScene_setEnableRenderWorldToTexture` `0x0066_d000`) never produced a texture. `EffectDrawView` looked up `"RWTT"` in `TextureFetcher`, failed, and silently dropped all 40 flying ground chunks (`draw 11..50`, `flags=0x8048`). Similarly `"D3D11FrameBuffer"` was not recognized alongside `"FrameBuffer"`.
4. **Vertex validation & rasterizer state mismatches:**
   - `VfxGroundSpecialShader` and Z-clear shaders never read vertex color (leaving unwritten `0xCDCDCDCD` slots), and `VfxGroundSpecialShader` never reads UV where `|worldY| <= 0.1`.
   - `VSP_ENABLE_NCLIP` (`0x8000`, `VfxZWriteNClipShader` / `VfxAdditiveNClipShader` / `VfxETNBledingZWriteNClipShader`) sets D3D11 `CullMode = FRONT, FrontCounterClockwise = false`, which maps to `CullMode.Back` under `Gd.Space.Point`'s X-mirror without index reversal (matching `ClassicMaterials.StateOf`), whereas `ClassicEffect.shader` had hardcoded `Cull Off`.
   - `VSP_ALPHA_TEST_ENABLED` (`0x100000`, threshold `0.03`) and textured `VSP_ALPHA_NO_BLENDING` (`0x208`, threshold `0.003`) lacked alpha clip discard.

## Exhaustive census of battle moves and effects (before and after)

Scanned all 581 `magicFiles/FFX/magic_*.dll` against `FFX.exe`'s magic slot table (`0x8634e8`) and verified live across developer-save battles (`sins02_03` Gemini, `sins02_04` Behemoth King, `sins02_02` Adamantoise, `kami03_00` Iron Giant, `bika01_04` Sandworm, `mtgz06_06` Behemoth, `nagi00_00` Ifrit & Bahamut summons):

| Class / VSP flag | Affected magic files / moves | Before | After |
|---|---|---|---|
| **RWTT + `VSP_GROUND_SPECIAL` (`0x80000000`) + `VSP_PERS_Z_BUF_CLEAR` (`0x10000000`) + `VSP_ENABLE_NCLIP` (`0x8000`)** | 10 `movie_disp2` moves: `magic_0272` (Leaping Swing / Shinryudan), `magic_0273` (Double Reaper), `magic_0201` (Heave / Pop Fly), `magic_0203` (Meteor), `magic_0298` (Earthquake), `magic_0307`/`0563`/`0605`/`0612` (Ifrit / Dark Ifrit / Belgemine Hellfire), `magic_0350` (Metamorphosis); plus `opp_draw_part 0x2000`: `magic_0170`/`0607` (Bahamut Mega Flare) | Giant flat grey floor polygon (`0x80000000` -> untextured `Form=3`), dropped crater Z-clear (`0x10000000`), all 40 flying floor slabs (`tex=RWTT`, `0x8048`) silently dropped | Lazy 512x512 top-down orthographic RWTT floor snapshot rendered once per move activation; textured 3D ground slabs rise & settle seamlessly into the battlefield floor with clean Z-clear fissure and seamless `|y| <= 0.1` collar in both Remastered & Classic and on both Vulkan & OpenGL Core |
| **`VSP_GRAY_SCALE` (`0x4000`)** | Every petrify/shatter break mesh (`createGT3MeshBreakRenderDataBuffer`), reproduced live on `kami03_00` Iron Giant (`m181`, 10,488 verts, 51.5% view share) | Solid flat white untextured silhouette (`0x4000 & 8 == 0` -> `Form=3`) | Real textured greyscaled (`(r+g+b)/3`) shattering 3D shards preserving full monster armor detail |
| **`VSP_Z_BUF_CLEAR` (`0x40000000`)** | 10+ moves (`magic_0020` Scan, `0424` Sunburst/Dark Matter, `0515`/`0611` Delta Attack, Anima Oblivion) + battle engine Z-clear in every battle | Skipped when `ColorMask == 0`; wrong depth func | Clip-space Z-clear with `ZTest Always`, `ZWrite On`, `ColorMask 0`, and `UNITY_REVERSED_Z` depth mapping |
| **`VSP_NOISE_BLUR` (`0x20000000`) / `VSP_NOISE_BLUR_ADDITIVE` (`0x08000000`) + `D3D11FrameBuffer`** | `magic_0276` (Sonic Tail / Space-Time Vorpal), `magic_0350` (Metamorphosis), `magic_0706` (Judgment Day) | Untextured flat quad; `"D3D11FrameBuffer"` rejected by `TextureFetcher` | Clip-space `Form=9` sampling resolved screen copy (`_ffx_effect_copy`) with `ZTest Always` |
| **`VSP_SCREEN_FILTER` (`0x10000`)** | `magic_0430`, `magic_0588` (Summon) | Untextured flat quad | Clip-space `Form=10` (`t * i.c`) with `ZTest Always`, `ZWrite On`, and correct D3D11 vs OpenGL V-orientation |
| **`VSP_DTT_SPECIAL` (`0x1000`)** | Anima dismiss (`VfxDttSpecialShader`) | Untextured flat quad | Textured `Form=11` (`t.rgb * i.c.rgb, i.c.a`) |
| **`VSP_ALPHA_TEST_ENABLED` (`0x100000`) / textured `VSP_ALPHA_NO_BLENDING` (`0x208`)** | Ground/dust/decal effects using alpha-tested VFX passes | Transparent texels wrote depth / bled borders | `_AlphaClip` discard (`0.03` / `0.003`) |
| **Unaffected census battles** | Summon entries (`nagi00_00` Ifrit, Bahamut), `sins02_02` Adamantoise (`magic_0278`), `sins02_04` Behemoth King, `bika01_04` Sandworm | Standard flags (`0, 8, A, B`), already textured | Unchanged; zero RWTT allocation or FFI polling |

## Fix summary

- **Native (`native/ffx-unity-core/src/rwtt.rs`, `abi/fx.rs`, `game.rs`, `lib.rs`, `include/ffx_unity_fx.h`, `tests/smoke.c`):**
  Read-only post-observer hook on `PhyreScene_setEnableRenderWorldToTexture` (`0x0066_d000`) capturing `generation`, `enabled`, `map_code` (`+0xfaf4`), 16-float matrix (`+0xfc04`), and ortho bounds (`+0xfc44/+0xfc54/+0xfc4c/+0xfc5c`) into a 96-byte `"RWTT"` wire record exported via `ffxu_fx_rwtt`.
- **Unity interop & RWTT target (`Interop/FfxGame.Fx.cs`, `Interop/FfxGame.cs`, `Runtime/Effects/RwttTarget.cs`, `Runtime/Effects/EffectRenderPasses.cs`, `Runtime/OffscreenRoomClip.cs`):**
  - `RwttCamera.Build` reproduces `h3_glue63.rs::build_camera` (exact row-major `View0 * A * RotY(pi/2)` matrix math, `0x0c04`/`0x0b48` coordinate swap, x10 scale, ortho projection) in Unity's X-mirrored space.
  - Lazy 512x512 `R8G8B8A8_UNorm` `RTHandle`, allocated only when a battle draw references `"RWTT"`, polled at most once per `Build()` when RWTT is active (zero FFI/allocation cost otherwise), and rendered once per RWTT activation/generation/look change by `EffectRenderPasses.RwttPass` at `RenderPassEvent.BeforeRendering`.
  - `RwttPass` uses `OffscreenCameraGlobals.Apply` + `OffscreenRoomClip.Capture`/`Begin`/`End` (with new `RasterCommandBuffer` overloads on `OffscreenRoomClip`), a 24-bit depth-stencil transient target, `AccessFlags.Write` / `AccessFlags.ReadWrite` (avoiding `WriteAll`/`Discard` which skipped depth clear on forward-Z OpenGL Core), and explicit `ClearRenderTarget(true, true, ...)` so Vulkan and OpenGL Core match identically.
- **Effect draw pipeline & shader (`Runtime/Effects/EffectDrawView*.cs`, `Runtime/Shaders/Resources/ClassicEffect.shader`):**
  - Full `LookOf` classification for all special VSP flags (`Forms 5..11`), `D3D11FrameBuffer` support, `CullMode.Back` for `VSP_ENABLE_NCLIP`, `_AlphaClip` for `0x100000`/`0x208`, depth-only Z-clear draw admission (`Mask == 0 && Write`), and vertex validation exemptions for unwritten vertex color (`IgnoresVertexColour`) and flat-collar UVs (`|y| <= 0.1`).
  - `ClassicEffect.shader` implements `GroundSpecialForm` (5), `PersZClearForm` (6), `ZClearForm` (7), `GrayScaleForm` (8), `ClipSpaceTexForm` (9), `ClipSpaceScreenFilterForm` (10), `DttSpecialForm` (11), `_TexRenderTarget` OpenGL-only V-flip, `_Cull`, and `_AlphaClip`.

## Tests (fail first / pass after)

- **Fail before fix (`.scratch/unity-EditMode.qnyjD27G.xml`):** 3/3 new `GroundEffectsTests` failed on unmodified code (`GroundSpecialLookIsTexturedWritesDepthAndIsNotUntexturedForm3`, `PersZClearAndZClearWriteDepthAlwaysWithZeroColorMask`, `SpecialExclusiveVspShadersWithoutBit8RemainTextured`).
- **Pass after fix:**
  - `tools/native.sh clippy` & `tools/native.sh test` (includes `rwtt::tests::reads_scene_tracks_generation_and_encodes_96_bytes`, `rwtt::tests::unmapped_scene_returns_none`, and `smoke.c` `ffxu_fx_rwtt` symbol check): **PASS** (0 warnings, 0 failures).
  - `tools/unity.sh check`: **FFXU compile ok**.
  - `tools/unity.sh test EditMode "Effect|Battle|Fire|Summon|GroundEffects|OffscreenStage"` (`.scratch/unity-EditMode.dURbpYi7.xml`, 8 `GroundEffectsTests` including RWTT camera math, NClip X-mirror cull, OpenGL forward-Z depth-clear guard, and shader wire checks): **471 passed, 0 failed, 4 skipped**.
  - Broad EditMode regression (`Effect|Battle|Fire|Summon|GroundEffects|OffscreenStage|Water|Shader`, `.scratch/unity-EditMode.mXrmNhWs.xml`): **574 passed, 0 failed** (4 skipped; external `RealDataIsolation` inconclusive due to live desktop player PID 770245).
  - `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ground-effects tools/xleft.sh --host x-left sweep 7 15 27`: **3/3 PASS** (`7`: mean 9.224, `15`: mean 6.891, `27`: mean 6.681; 3/3 exact map/update matches, 3/3 within 12/255).

## Visual verification (all inspected upright)

All live runs executed on `x-left` with `FFXU_LOG_SCAN=fail` (**0 exceptions** across every final run) and cleaned afterwards (`clean --all`):

- **Leaping Swing (`magic_0272`, `sins02_03`, Remastered, Vulkan):**
  - Before: `.scratch/ground-effects/inspect/rem-0214.png`, `.scratch/ground-effects/inspect/rem-0225.png` (giant solid grey floor polygon; flying slabs missing)
  - After: `.scratch/ground-effects/inspect/after-rem-0244.png`, `.scratch/ground-effects/inspect/after-rem-0252.png`, `.scratch/ground-effects/inspect/after-rem-0260.png` (real textured blue `sins02_a` floor slabs rising & settling cleanly; seamless collar; zero grey polygon)
- **Leaping Swing (`magic_0272`, `sins02_03`, Classic, Vulkan):**
  - Before: `.scratch/ground-effects/inspect/cla-0214.png`, `.scratch/ground-effects/inspect/cla-0225.png` (identical solid grey floor polygon)
  - After: `.scratch/ground-effects/inspect/after-cla-0254.png`, `.scratch/ground-effects/inspect/after-cla-0264.png` (matching textured blue slabs & seamless collar)
- **Leaping Swing (`magic_0272`, `sins02_03`, Remastered, OpenGL Core `--api glcore`):**
  - After: `.scratch/ground-effects/inspect/after-gl2-0340.png`, `.scratch/ground-effects/inspect/after-gl2-0350.png`, `.scratch/ground-effects/inspect/after-gl2-0360.png` (pixel-for-pixel match with Vulkan after fixing `RwttPass` forward-Z depth clear)
- **Double Reaper (`magic_0273`, `sins02_03`):**
  - Before: `.scratch/ground-effects/inspect/before-rem-double-reaper-0372.png` (identical solid grey floor polygon); loaded & verified clean with 0 exceptions in both Remastered (`20261215-020610-361089.log`) and Classic (`20261215-020716-385867.log`) after-runs.
- **Iron Giant shatter (`VSP_GRAY_SCALE` `0x4000`, `kami03_00`, Remastered, Vulkan):**
  - Before: `.scratch/ground-effects/inspect/before-ig-0598.png` (giant solid flat white silhouette covering 51.5% of screen)
  - After: `.scratch/ground-effects/inspect/after-ig-0640.png`, `.scratch/ground-effects/inspect/after-ig-0646.png` (crisp textured greyscaled `m181` stone-armor shards shattering in 3D)

## GPU cost (`--exclusive` windowed on `x-left`, Remastered `sins02_03` Leaping Swing, 1861x1024)

- **Before (`20261215-001623-1463811.log`):**
  - `GPU during the run: others 0.5% on average, 1.3% at most (00:16:29 gnome-shell:1.3), over 13 samples; GPU busy 51% on average; shader clock 800-1915 MHz, memory clock 100-875 MHz; box CPU busy 28% on average, 36% at most`
  - `247.4 fps, p99 6.60 ms; work 3.74/5.39/6.30 ms, render 0.87/1.27/1.52 ms, gpu 2.75/3.54/3.76 ms (mean/p95/p99); 309 draws, 4.2 KB GC/frame`
- **After (`20261215-022722-926568.log`):**
  - `GPU during the run: others 0.5% on average, 1.3% at most (02:27:28 gnome-shell:1.3), over 13 samples; GPU busy 54% on average; shader clock 800-1700 MHz, memory clock 100-875 MHz; box CPU busy 28% on average, 34% at most`
  - `244.9 fps, p99 6.84 ms; work 3.79/5.47/6.56 ms, render 0.87/1.22/1.50 ms, gpu 2.77/3.65/3.97 ms (mean/p95/p99); 312 draws, 4.0 KB GC/frame`
- **Delta:** `+0.05 ms` work mean (`+0.08 ms` p95), `0.00 ms` render mean (`-0.05 ms` p95), `+0.02 ms` GPU mean (`+0.11 ms` p95, +0.7%), `-0.2 KB` GC/frame, with zero per-frame RWTT overhead outside RWTT moves.

## Owner check

In battle on `sins02_a` (Remastered or Classic, Vulkan or OpenGL), let Gemini use Leaping Swing or Double Reaper — the battlefield floor now cracks and lifts into textured blue ground slabs with no grey sheet — and finish off an Iron Giant (or any shattering/petrified fiend) to see textured greyscaled shards instead of a flat white cutout.
