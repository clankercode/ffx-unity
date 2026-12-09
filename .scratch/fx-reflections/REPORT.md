ready de8fb71f

## Causes & fixes
1. **Inverted DTT Y**: `KeDttSpr`/`KeDttMdl` emit y-up 16:9 UVs (`v=0` bottom), opposite to the distortion grid's y-down UVs. Commit `0f7cc0e` put `uv.y=1-uv.y` under `#if !UNITY_UV_STARTS_AT_TOP`, inverting fire/magic/water DTT effects on Vulkan and OpenGL (sampling sky/trees inside lower-screen flames).
2. **Aspect/camera/blend shift**: Raw 16:9 UVs shift at 21:9/4:3/portrait (`0.762×` at 21:9) and drift under own cameras or 2×/4× `EffectBlend`.
3. **MSAA copy**: `EffectRenderPasses.Copy` and `ScreenPass.Overlay` inherited MSAA 2×/4× instead of resolving for `TEXTURE2D_X`.

Fixes (C#/HLSL only; URP pass/shader bug):
- `StateView3D.cs:140-162,301-314,2968-2976`: un-interpolated 16:9 `GameViewProjection` for current/previous snapshots (`WorldToCameraOf`, `GameViewProjectionFor`, `IsGameCameraActive`).
- `EffectRenderPasses.cs:66-85,122-136,162-259`: resolve MSAA (`MSAASamples.None`, `bindTextureMS = false`) in `Copy`/`Overlay`; bind `_ffx_game_vp`, `_ffx_fb_params`, `_ffx_fb_texel` via `FrameBufferSample`.
- `ClassicEffect.shader:44-125`: project un-blended `i.p` via `_ffx_game_vp`, recover `deltaUp = i.uv - expectedUp`, scale by `Viewport.LayerScaleX/Y` (negating Y under `#if UNITY_UV_STARTS_AT_TOP`), add to `GetNormalizedScreenSpaceUV(i.p)`, clamp half-texel, fall back to `screenUv` when `gameClip.w <= 1e-2` or invalid.
- `EffectsWireTests.cs:54-205`, `FxReflectionsSelfTest.cs`, `Effects/README.md:3`: tests, live self-test, docs.

## Pictures (`.scratch/fx-reflections/`)
- Battle Ifrit (16:9 & 21:9, Remastered & Classic): `{before,after}-ifrit-{remastered,classic}-{16x9-1280x720,21x9-1680x720}.png`
- Battle Meteor Strike / spell / RS 0.5+FSR1 / GL / MSAA4: `{before,after}-ifrit-meteor-21x9-1680x720.png`, `before-spell-water-1-1280x720.png`, `after-spell-fire-1861x1024.png`, `after-ifrit-remastered-{rs50-21x9-1680x720,gl-21x9-1680x720,msaa4-1861x1024}.png`
- Field fire (`klyt01`): `{before,after}-field-klyt01-{remastered,classic}-{16x9,21x9}.png`

## Checks & cost
- `tools/unity.sh check`: `FFXU compile ok` (0 errors).
- `tools/unity.sh test EditMode "Water|Fire|Reflect|Effect|Ssr"`: `178 passed, 0 failed, 4 skipped`.
- `tools/xleft.sh sweep 7 15 27`: `3/3 PASS` (`7: 9.38`, `15: 6.897`, `27: 6.68`; median/worst `6.897/9.380`).
- Cost (`--exclusive` x-left, Ifrit, 1861×1024, Remastered, Vulkan, mean/p95 ms):
  - Before (1398 f): main `3.183/3.523`, render `0.969/1.241`, GPU `2.483/3.592`. `GPU during the run: others 0.5% on average, 1.0% at most (01:56:17 gnome-shell:1.0), over 14 samples; GPU busy 44% on average; shader clock 800-1855 MHz, memory clock 100-875 MHz; box CPU busy 19% on average, 25% at most`
  - After (1434 f): main `3.123/3.515`, render `0.954/1.193`, GPU `2.441/3.608`. `GPU during the run: others 0.5% on average, 1.1% at most (02:39:03 gnome-shell:1.1), over 14 samples; GPU busy 44% on average; shader clock 800-1325 MHz, memory clock 100-875 MHz; box CPU busy 18% on average, 25% at most`

## Follow-ups & owner check
- Out-of-scope: `--water-reflect=ssr` (`Water.hlsl:74-86`) double-flips Y on Vulkan RTs; `FfxuRemasterFire`/`UnderwaterLook`/`Footprints` read MSAA `activeDepthTexture` unresolved.
- **Owner check**: Summon Ifrit in Mi'ihen at 21:9 (Remastered & Classic, 2×, 100%/50% RS+FSR1, FXAA & MSAA 4×), cast Fire/Water, Meteor Strike, Hellfire, and check field fires: distortions reflect only what is behind each effect.
- Left in `.scratch/fx-reflections/`: `PROMPT.md`, `REPORT.md`, 23 cited PNGs.
