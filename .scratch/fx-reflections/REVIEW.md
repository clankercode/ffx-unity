review fx-reflections: land with follow-ups
da0ef3a8

# Review of B186 fx-reflections (Opus, high effort)

I reviewed `git diff ffxu-dev...HEAD` at the lane's code head de8fb71f, after merging ffxu-dev (B181 + B185 hair) as
da0ef3a8. There were no conflicts. I made no code changes, so line 2 is the merge commit.

## Findings

No blocking bugs.

1. **Lane fix 1 (Y flip) is right.**
   - Old behaviour: the `#if !UNITY_UV_STARTS_AT_TOP` flip from 0f7cc0e turned the sample upside down on both APIs.
   - New behaviour (`ClassicEffect.shader:96-107`): it flips only the game's UV delta on top-origin APIs and anchors
     it at the fragment's own screen UV.
   - Checked live on Vulkan on x-boss in 21:9, 4:3 and portrait windows. The 16:9 evidence is the lane's pictures.
2. **Lane fix 2 (aspect and own cameras) is right.**
   - How it works:
     - the vertex shader projects the un-blended position with the game's 16:9 view-projection
       (`ClassicEffect.shader:69`, `StateView3D.cs:157-160` and `:333-339`);
     - the fragment shader scales the game's offset by the layer scale.
   - Guards (`:97-101`):
     - mode 1 throws away |delta| > 1.5 (behind the camera or garbage);
     - mode 2 (FFXU's own cameras) also throws away |delta| > 0.5 and clamps to ±0.25.
   - The result is clamped to the frame buffer's texel bounds.
   - Smoothness:
     - `GameViewProjectionFor` (`StateView3D.cs:157`) picks the VP of the update the effect was captured in;
     - the deltas are small offsets added to a blended screen position, so ×2/×4 blending moves the anchor smoothly
       and the offset stays at the game's value;
     - at a cut, the VP and the capture switch on the same update, so neither runs ahead of the other. This is from
       reading the code: I didn't record a cut frame by frame.
3. **Lane fix 3 (MSAA resolve) is right, and adds no copy when MSAA is off.**
   - `EffectRenderPasses.cs:81`: `Copy()` already ran only when `draw.NeedsCopy` (`:51`). It now also makes its
     target single-sample (`bindTextureMS=false`). That is the same copy, not an extra one.
   - `ScreenPass.Overlay` (`:128-132`) resolves only `if (srcDesc.bindTextureMS)`.
   - Readers of the overlay's colour target after it: TalkHoverOutline, BattleTargetOutline (its own non-MS desc),
     DreamPass, Ui2dOverlayPass and ShatterPass. None of them read the old MS texture, so nothing broke.
   - OpenGL Core never has an MS colour here, because MSAA can't be selected there (below).
4. **Zero GC and IL2CPP safety.**
   - `FrameBufferSample` (`EffectRenderPasses.cs:167`) is a static class with value-type math.
   - The new allocations are all in `FxReflectionsSelfTest`.
   - No reflection or generics over value types that IL2CPP would strip.
   - No new `multi_compile`/`shader_feature` keywords: the new code sits inside the existing FFX_FRAME_BUFFER
     variant, so there are no new variants.

## The lane's out-of-scope notes

- **Water SSR double flip (`Water.hlsl:74-86`): refuted.**
  - `FfxuScreenOf` flips once under `UNITY_UV_STARTS_AT_TOP`.
  - Then `TransformNormalizedScreenUV` applies `uv.y = 1-(uv.y*_ScaleBiasRt.x+_ScaleBiasRt.y)`.
  - For render textures `_ScaleBiasRt` = (-1, 1, …) (URP `RenderingUtils.SetScaleBiasRt`), which makes that line the
    identity. The result matches `GetNormalizedScreenSpaceUV`.
  - Live: `--selftest-water --water-warp=lchb05` on x-boss PASS.
    - Mirror drawn in 241/240/240 frames at ×1/×2/×4.
    - Classic changed 0.00%.
    - The SSR picture shows the shore reflected the right way up.
- **`activeDepthTexture` without MSAA resolve: refuted for every shipped setup. Written up as a robustness follow-up.**
  - Binders:
    - `FireReplacement.cs:1186` (`FfxuRemasterFire.shader` LOAD on TEXTURE2D_FLOAT);
    - `UnderwaterRuntime.cs:256`;
    - `Footprints.cs:207`;
    - also `FallingWaterRuntime.cs:492` and `PyreSmoke.cs:1279` (attachment only).
  - Why it is safe today:
    - URP 6.3 builds the camera depth with `bindTextureMS = !resolveDepth && hasMSAA`, where
      `resolveDepth = MultisampleDepthResolveSupported() && nativeRenderPassesEnabled`;
    - PC_Renderer has native render passes on;
    - FFXU allows MSAA 2×/4× only when `AntiAliasingSettings.MsaaSupported` (`:53`, the same capability);
    - so whenever MSAA is on, the depth is resolved. On OpenGL Core, MSAA falls back to SMAA and logs it
      (`AntiAliasingRuntime.cs:95`).
  - Live: azit03 (fire room) at MSAA 4× and at SMAA on x-boss Vulkan.
    - Both PASS, with no fallback line, so MSAA really ran.
    - The fire light on the floor and the ground shadows look the same in both.
    - Floor RGB means 81.4/59.0/33.3 vs 82.7/59.5/33.0; wall 135.0/82.8/32.8 vs 132.8/78.6/31.1.
  - It would break only if native render passes were turned off or the MSAA gate were removed.
  - `GroundShadowView.cs:633-634` already prefers `cameraDepthTexture`; the others could do the same (follow-up).

## Checks

- Merge of ffxu-dev into da0ef3a8: clean. Native rebuilt.
- `tools/unity.sh check`: "FFXU compile ok".
- `tools/unity.sh test EditMode "Water|Fire|Reflect|Effect|Ssr|Underwater"`: 241 total, 237 passed, 0 failed,
  4 skipped.
- Player build OK.
- Lane self-test `--selftest-fx-reflections` on x-boss (Vulkan, `--language=en`), 0 exceptions each:
  - 1680×720 (21:9): PASS, 32 FrameBuffer draws (battle 3,0,0 fallback). Diagnostics: projected Y down matches the
    game's UVs.
  - 960×720 (4:3), ×4, MSAA 4×: PASS, 32 draws, layerScaleX 1.333.
  - 720×1280 portrait, ×2: PASS, 28 draws.
- Water self-test (above): PASS.
- azit03 field at MSAA 4× and at SMAA (above): PASS, 0 FrameBuffer draws in that room (its fires are FFXU's
  remastered fire).
- No code changed, so no sweep was needed.

## Pictures, one by one

- Lane, 21:9 Ifrit before/after.
  - Before: grass and sky pasted inside the flames, from the wrong part of the screen.
  - After: the flames distort the fire and the ground right behind them.
  - This is the real evidence for the fix.
- Lane, 16:9 before/after: Ifrit is in a different pose in each picture, so the pair is weak evidence. The after
  picture is correct.
- Lane, klyt01 field pair: almost the same, because that room has no visible FrameBuffer draw.
- Lane, after pictures for OpenGL, render scale 50% + FSR1, and MSAA 4×: the distortion sits behind the effect in
  each. My review ran none of these configurations myself.
- Mine, 4:3 ×4 MSAA 4×: Ifrit's flames in fire colours, with no sky or sea inside them; the edges are smooth.
- Mine, portrait ×2: the same; the flames are narrower and the distortion stays inside them.
- Mine, water lchb05 clear/planar/ssr: consistent; nothing upside down.
- Mine, azit03 MSAA 4× vs SMAA: the same picture.

## Cost (x-left `--exclusive`, 1861×1024 Remastered, 20 s; base = build 109, lane = da0ef3a8)

Work is main-thread work; times are mean/p95/p99 in ms.

| scene | build | fps | work | render | GPU | draws | GC |
|---|---|---|---|---|---|---|---|
| field azit03 (devsave 66) | base | 277.7 | 3.23/4.95/5.77 | 0.91/1.26/1.42 | 2.93/3.00/3.03 | 381 | 0.5 KB |
| field azit03 (devsave 66) | lane | 272.3 | 3.30/5.16/6.02 | 0.92/1.28/1.42 | 2.95/3.02/3.43 | 378 | 0.5 KB |
| summon cdsp00_a (devsave 32, 3,0,0) | base | 296.4 | 3.06/4.14/4.61 | 0.91/1.25/1.41 | 2.37/3.54/3.59 | 430 | 0.9 KB |
| summon cdsp00_a (devsave 32, 3,0,0) | lane | 277.0 | 3.36/4.74/5.56 | 0.91/1.24/1.44 | 2.54/3.58/4.69 | 431 | 0.9 KB |
| summon, rerun | base | 298.4 | 3.03/4.13/4.63 | 0.92/1.25/1.40 | 2.35/3.54/3.90 | 381 | 0.9 KB |
| summon, rerun | lane | 299.2 | 3.02/4.06/4.46 | 0.91/1.23/1.35 | 2.35/3.54/3.59 | 431 | 0.9 KB |

GPU during the runs:

- base field: "others 0.4% on average, 1.3% at most (03:57:06 gnome-shell:1.3), over 14 samples; GPU busy 66% on
  average; … box CPU busy 26% on average, 34% at most".
- lane field: "others 0.4% on average, 1.3% at most (04:00:49 gnome-shell:1.3), over 14 samples; GPU busy 65% on
  average; … box CPU busy 29% on average, 48% at most".
- base summon: "others 0.4% on average, 1.2% at most (03:59:03 gnome-shell:1.2), over 19 samples; GPU busy 57% on
  average; … box CPU busy 26% on average, 38% at most".
- lane summon: "others 0.5% on average, 1.2% at most (04:02:33 gnome-shell:1.2), over 20 samples; GPU busy 57% on
  average; … box CPU busy 44% on average, 59% at most".
- base summon rerun: "others 0.4% on average, 1.2% at most (04:03:49 gnome-shell:1.2), over 19 samples; GPU busy 58%
  on average; … box CPU busy 25% on average, 31% at most".
- lane summon rerun: "others 0.5% on average, 1.1% at most (04:04:41 gnome-shell:1.1), over 18 samples; GPU busy 59%
  on average; … box CPU busy 25% on average, 28% at most".

The cost is flat.

- Field: the lane is within +0.07 ms of base for mean work and +0.02 ms for mean GPU. azit03 has 0 FrameBuffer draws,
  so the new shader path doesn't run there.
- The first lane summon run had +0.30 ms work and +0.17 ms GPU, but the box CPU was busier during it (44% vs 26%).
  The back-to-back rerun was flat: work 3.02 vs 3.03, render 0.91 vs 0.92, GPU 2.35 vs 2.35 ms mean, and p95 equal or
  lower.
- Base draw counts vary between runs (430 vs 381) depending on the frames in the window. The lane's 431 matches the
  first base run.

## Owner check

> In the Ifrit battle at Mi'ihen (your 2026-12-09 23:56 report), and in any battle with Fire, Water or a summon, the
> heat haze and water ripples bend only what is right behind the effect. You should not see a patch of sky, grass or
> sea from elsewhere on the screen. Try it in a wide (21:9) or a 4:3 window, at ×2/×4 speed, and with MSAA 4×.

## Follow-ups

1. Depth readers `FireReplacement.cs:1186`, `UnderwaterRuntime.cs:256`, `Footprints.cs:207` and
   `FallingWaterRuntime.cs:492` should prefer `cameraDepthTexture` as `GroundShadowView.cs:634` does. That keeps them
   safe if native render passes are ever turned off or the MSAA gate changes. This is not a bug today.
2. `FxReflectionsSelfTest` finds the "Summon" row by its English text: in Japanese it fails, so run it with
   `--language=en`. Its default battle falls back to 3,0,0 (underwater), not the owner's Mi'ihen Ifrit room.
3. `GameViewProjectionFor` (`StateView3D.cs:157`) falls back to the current VP when a capture is older than the
   previous update. That is fine at ×1-×4, but a capture two or more updates old would use a one-update-newer camera.
4. My review ran no OpenGL Core, render-scale 50% + FSR1 or FXAA player runs. The lane's after pictures for those
   look right; a build check covers the rest.
