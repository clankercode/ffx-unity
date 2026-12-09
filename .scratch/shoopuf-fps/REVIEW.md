review shoopuf-fps: land with follow-ups
0d69384f

Reviewer: independent high-effort review (Opus). Lane head was b1f575e5 (code at 9868c484). I merged ffxu-dev twice
(e08d04f0, then 0d69384f at ffxu-dev 2c124c16, which includes B198 0d8d9e22, B199, B200, B191 and B193). Both merges
were clean. My only code commit is 5454593b. 0d69384f is the merged head I reviewed and tested.

## Findings and fixes

1. **FIXED (5454593b): the mirror's clear colour was not linear.** The old mirror camera cleared through URP, which
   converts `backgroundColor` with `ConvertSRGBToActiveColorSpace`. RenderGraph `TextureDesc.clearColor` is not
   converted, and the project runs in linear colour space. So the new pass cleared empty-sky mirror pixels to the
   sRGB value, which is too bright.
   - The fix is `WaterRuntime.MirrorClear` (`WaterRuntime.cs:553`, used at `:672`). It returns `background.linear`
     under Linear and the raw colour under Gamma.
   - The test is `WaterRulesTests.TheMirrorClearsToTheCamerasBackgroundAsUrpWould` (`WaterRulesTests.cs:153`). It
     covers the Linear, Gamma and black cases.
2. **The lane's own cost comparison is unreliable.** Its x-boss before and after runs had load 59.42 against 14.87
   and different arguments. My x-left exclusive numbers below replace them. The direction holds and the size is
   smaller: main-work p95 falls by 1.40 ms here, against the lane's claimed 2.55 ms.
3. **Mitigated: stale per-camera globals at BeforeRendering.** `MirrorPass` (`WaterRuntime.cs:791`, event at
   `:815`) runs before URP's `SetupRenderGraphCameraProperties`. During the pass, `_ScaledScreenParams`,
   `_ProjectionParams`, `_Time` and `_ScaleBiasRt` still hold the previous camera's values. The pass sets its own
   view/projection, `_WorldSpaceCameraPos`, the mirror flag, ShadowId 0 and SeeFromId 0 (`:896-926`). The shaders it
   draws early-out under `_FfxuWaterMirror`, so the pictures show no harm. A future shader that reads screen params
   in the mirror would get the previous camera's values. Follow-up.
4. **Main camera state is restored.** The pass uses its own RenderGraph target and inverts culling only inside its
   command buffer (`SetInvertCulling(true/false)`, `:921/:926`). RenderGraph then sets up the main camera's
   matrices, viewport, y-flip and target as usual, which covers MSAA, render scale, FSR and both GL and VK.
   `GL.invertCulling` stays false, so `OffscreenStage.MayDraw` is unaffected. `_FfxuWaterReflection` is set with
   `SetGlobalTextureAfterPass` (`:910`), and RenderGraph clears it between runs, so no texture survives a graph run.
   - RTs come from the RenderGraph pool. No RT leaked across room changes, F7 or the reflections setting.
   - I tested only the 16:9-ish window sizes, 1861×1024 and 1280×720; the aspect comes from the camera.
   - SSAO, SSR, shadows, the depth copy, underwater, B186, outlines and FX capture were unchanged: Classic pictures
     match exactly and the sweep matches.
5. **The mirror's shadow and AO look match the old one.** The mirror culls with
   `cullingOptions &= ~ShadowCasters` (`:660`) and draws with ShadowId 0. The old mirror camera also skipped
   shadows and AO in the reflection. No per-camera passes are lost, because the main camera's passes run unchanged.
6. **No work where there is no mirror.** The pass is enqueued only when a water planar mirror is active. In Classic
   the pictures are identical before and after (0.00 % diff in every room). Battle, Low and off follow the old
   gates.
7. **The docs are stale.** The `OffscreenStage.cs:8-17` doc comment still describes the old SubmitRenderRequest
   mirror and `GL.invertCulling`. Follow-up; not in the lane's diff.
8. **StateReader is correct.**
   - `F32`, `F64` and `Vec3` use `MemoryMarshal.Read` on little-endian (`StateReader.cs:56-67`). `Read` has no
     alignment requirement, so unaligned offsets give the same floats.
   - `Floats` (`:107-116`) rejects with the same `FormatException("game-state snapshot cut short")` before it
     allocates. The check is an unsigned compare, so a negative n is refused too.
   - n == 0 still returns an empty array. Big-endian falls back to one float at a time.
   - It reuses the `was` array, so it makes no new allocation. It uses no reflection, so it is IL2CPP-safe.
9. **The cloth cache is OK.**
   - The cache is keyed by room generation (`ClothView.cs:274/315`), actor slot and update number. It is cleared on
     model swap and rebind (`:241`, `:465`).
   - `PickSwappedCacheSlot0` (`:594`) keeps the slot that holds `keepUpdate`. So `prev` is the last update's `cur`
     across ×2/×4, pause and skipped updates, and a stale update is recomputed rather than reused.
   - `EvalSwappedSurface` (`:667+`) uses the w=-1 sentinel with weights clamped, and `:565` falls back to `cur` for
     an unweighted texel. That is the NaN guard.
   - One weakness: a same-room reload that reuses an update number could hit the cache. The existing `_frames`
     cache has the same weakness. Follow-up.
10. **B198 interplay is independent.** B198 pins roots in the mesh's uv2 mask
    (`HighDetailClothRetarget.ApplyDisplacementUvs`). This cache holds only `_ffx_cloth` atlas texels and never
    touches uv2.
    - Live on the merged player (HD kami01, ×1 and ×2, Remastered), c101, c102, c103, c104 and c107 have root
      offset 0.0000, with tips 0.05-0.17.
    - c106 Lulu fails: maxRootOff 0.0220, maxRootW 0.2741. This is B198's own known follow-up 1, which was already
      present before this lane and does not come from it.

## Cost (genk10 ×1.5, x-left exclusive, Vulkan RX 5700 XT, 1861×1024, Remastered, render scale 1, SMAA)

These are three alternated before/after pairs of 15 s each, using `--bench=field --devsave=48 --bench-warp=291,0`.

- "Before" is build 111 (860db196). "After" is 5454593b.
- Values are the mean of three runs, in ms; each cell is mean / p95 / p99.
- Other GPU use during the runs averaged 0.5 % and peaked at 1.4 %.

| metric | before | after | change |
|---|---|---|---|
| main work (minus present wait) | 4.926 / 6.901 / 7.673 | 4.003 / 5.501 / 6.028 | −0.92 / −1.40 / −1.65 |
| render thread | 1.103 / 1.417 / 1.557 | 0.872 / 1.195 / 1.315 | −0.23 / −0.22 / −0.24 |
| GPU frame | 3.511 / 4.583 / 4.645 | 2.976 / 4.418 / 4.582 | −0.54 / −0.17 / −0.06 |
| GC KB/frame | 4.92 | 4.12 | −0.80 |
| fps | 191.3 | 232.6 | +21.6 % |

The runs were steady. Main-work means were 4.919, 4.926 and 4.932 before, and 4.005, 4.006 and 3.997 after.

GC per frame is not zero. It was already about 4.9 KB per frame before the lane, and the lane lowers it. Follow-up.

## Pictures (`.scratch/shoopuf-fps-review/pics/`, x-boss hidden, 1280×720, `--selftest-water --water-shots`)

All Remastered and Classic runs pass, before and after:

- Kilika Port ptkl01 (devsave 7 plus `--water-warp`);
- Besaid bsil00;
- Luca lchb02;
- Macalania lake road mcyt00, a room the lane did not try.

The mirror drew in every frame at ×1, ×2 and ×4.

- Classic is identical before and after in every room.
- Remastered differs from before by these means, out of 255:
  - Luca 0.05-0.20;
  - Macalania 0.01-0.02;
  - Besaid 0.27-0.51 (the "clearer" option reads 3.28, from an NPC shadow's timing; that option has no mirror);
  - Kilika 0.34-1.68. Classic itself differs by 0.97 there because of the waterwheel and torch motion. The
    planar-high diff is only in the ripple phase of the piling reflections and the torch flame. The reflections
    themselves are the same.

## Checks (on 0d69384f unless noted)

- `tools/unity.sh check`: FFXU compile ok.
- `tools/unity.sh test EditMode "Water|StateReader|ModelDetail|Cloth|Anim|Battle|Ragdoll|Hair|Map"`: 523 total,
  517 passed, 0 failed, 6 skipped. It was 517/511/0/6 on e08d04f0. WaterRulesTests pass 36/36 with the new test.
- `--selftest-water`: PASS in all 4 rooms, both looks, before and after (above).
- `tools/xleft.sh sweep 7 15 27`: 3/3 self-checks pass, 3 exact map/update matches, all 3 within 12/255. The worst
  mean RGB diff is 9.212 and the median is 6.897.
- `--selftest-hair-roots` HD ×1/×2: 5/6 HD models pass. c106 fails, which is B198's known follow-up.
- Log scan of the HD run was clean. I saved a 180-frame HD clip of c107 at
  `.scratch/shoopuf-fps-review/hd/clip/`.

## Owner check

Replay the Moonflow Shoopuf ride (genk10) at ×1.5, 3440×1440 with upscaler 2. It should feel smoother than build
109 (about 20 % more fps on x-left). Then look at the water reflections in Kilika Port, Besaid and Luca: they should
look as before. Where the mirror shows empty sky, it now matches the camera's background instead of a brighter
colour.

## Follow-ups

1. Stale per-camera globals at BeforeRendering: set `_ScaledScreenParams`, `_ProjectionParams` and `_Time` for the
   mirror, or move the pass after camera setup.
2. The `OffscreenStage.cs:8-17` doc comment still describes the SubmitRenderRequest mirror and `GL.invertCulling`.
3. `ClothView.cs` overlaps B194 hd-sleeves (HD cloth and sleeves). Whichever lands second must merge the swapped-HD
   cache path.
4. The cloth cache key has no reload generation, so a same-room reload that reuses an update number could hit the
   cache. The `_frames` cache shares this.
5. The lane's x-boss before/after cost numbers are not comparable (load 59 against 15). Use the table above.
6. About 4 KB of GC per frame on genk10 was there before this lane.
7. c106 HD root pin (maxRootW 0.274) is B198's follow-up 1.
8. The water docs and devsaves: devsave 71 loads bvyt04, not Kilika Port. Use devsave 7 with
   `--water-warp=ptkl01`.
9. I did not record a dedicated ×2 clip of a swapped-HD Shoopuf rider. The HD ×1/×2 hair-roots self-test and the
   c107 clip stand in for it.
10. I tested only 16:9-ish aspects (1861×1024, 1280×720). Nothing in the pass depends on aspect, but 21:9 and 4:3
    were not shot.
