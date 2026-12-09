land with follow-ups
72e7e884

# B204 mirror-params: review (Opus, high)

Reviewed `ffxu-dev...lane/mirror-params` (code at 98ebe56c, REPORT 0c29f6cd) plus my docs commit 72e7e884.

## Verdict

The fix does what the brief asks, and the live probe reproduces exactly. `OffscreenCameraGlobals` matches URP 6.3
(read in `Library/PackageCache/com.unity.render-pipelines.universal@18b516defec3`):

- **Matrices.** `SetPerCameraShaderVariables` and `SetCameraMatrices` (`ScriptableRenderer.cs:232-405`):
  - `SetViewProjectionMatrices(view, non-GPU proj)`;
  - inverse P from `GL.GetGPUProjectionMatrix(proj, yFlipped)`;
  - `unity_WorldToCamera = FlipZ * V`, with C2W as its inverse.
- **Screen and depth.** Screen params and size are the offscreen target's; `_ZBufferParams` includes the reversed-Z swap;
  the ortho params, `_RTHandleScale = 1` and `_GlobalMipBias = (0, 1)` all match.
- **Time.** `SetShaderTimeValues` is matched. The lane's version also guards dt = 0, where URP would give Inf: harmless.
- **The rest.** `_ScaleBiasRt` and `_AlphaToMaskAvailable` match `DrawObjectsPass.cs:160-171`. All property IDs match
  `ShaderPropertyId`.
- **Y-flip.** The mirror decides the flip the same way as URP
  (`graphicsUVStartsAtTop && GetTextureUVOrigin(color) == BottomLeft`, `RenderingUtils.IsHandleYFlipped`).

Set/restore pairing:

- **MirrorPass.** `RecordCustomRenderGraphPasses(BeforeRendering)` is immediately followed by
  `SetupRenderGraphCameraProperties` (`UniversalRendererRenderGraph.cs:632-634`). That pass resets every camera global the
  helper writes, plus time; `DrawObjectsPass` resets `_ScaleBiasRt` and `_AlphaToMaskAvailable` before any FFXU scene
  shader reads them. The render function has no early return, and graph render functions don't unwind mid-pass, so
  there is no exception path that skips the restore.
- **Model stages** (spoils, enemy preview, portraits, party picker): they run in `beginContextRendering` or their
  `Graphics.ExecuteCommandBuffer` fallbacks, before any camera of the frame, so URP's per-camera setup restores
  everything.
- **Immediate drawers** (`LoadingView`, `MapRenderer`, `FireScreenProbe`): they run in `Update`/`LateUpdate`, never
  inside a camera render (checked: `MapView.LateUpdate` → `DrawRoom`/`DrawPicture`; `FireRuntime.LateUpdate` →
  `Flush`; `LoadingView.Update` → `Render`).
- **Blits in between.** The blits that can run between a drawer and the next camera (caustics, movie upscaler or
  frame-gen, side fill) read none of these globals.
- **LoadingView spare swap.** Eye, near and far are saved and restored in all four places, symmetric with view and
  projection.

Cost and safety:

- **GC.** Zero per frame: `Params` and `Resolved` are readonly structs, and `MirrorPass` holds its own frustum scratch
  arrays.
- **IL2CPP.** Safe: no reflection, no `Emit`, and the render function is a static lambda.
- **When off.** `LegacyMirrorGlobals` is `static readonly`, `BuildFlavor.IsDev &&` the flag, so a release build can't
  turn it on. The probe pass is created and enqueued only while `_globalsProbeCallback` is set (self-test only), so normal
  play pays one null test per frame.
- **Tests.** `EveryPreCameraSetupOffscreenPassSetsCameraGlobals` is a real class census (8+ files, fails on any new
  pre-setup drawer). The math tests check the round trips (near/far recovered through `ZBufferParams`, M·M⁻¹ = I,
  oblique projection, frustum containment), not values copied from the implementation.

## Fixes made

- `72e7e884` docs: the water README now describes the self-test's new GPU mirror-globals check and the two new dev flags
  (`--mirror-legacy-globals`, `--water-shots-hold`), which were documented nowhere.

No code fixes were needed.

## Checks run (all at 0c29f6cd code = 98ebe56c; verdicts read from logs/XML)

- `tools/unity.sh check`: `FFXU compile ok (dotnet: 15 projects)`, 0 `error CS`.
- `tools/unity.sh test EditMode "Water|FallingWater|Mirror|Offscreen"`: XML `result="Passed" total=102 passed=102
  failed=0`.
- `tools/unity.sh test EditMode "MapRenderer|LoadingView|Spoils|Portrait|PartyPicker|EnemyModel|FireScreenProbe"`: XML
  `result="Passed" total=127 passed=127 failed=0`.
- `tools/xleft.sh sweep 7 15 27` (x-left, own run folder): 3/3 PASS, 3 exact matches, median/worst 6.893 / 9.209
  (bsil00 9.209, klyt00 6.893, lchb00 6.681), the same as the lane's.
- Water probe, x-boss hidden, `--devsave=7 --water-warp=ptkl01 --selftest-water --look=remastered --assume-focus
  --render-scale=0.5 --upscaler=fsr1` (1280×720):
  - fixed: `mirror globals: scaled=640x360 screen=640x360 ... mipBias=(0.00,1.00)` → `selftest: PASS`;
  - `--mirror-legacy-globals`: `screen=1280x720 ... mipBias=(-1.00,0.50)` → `selftest: FAIL (_ScreenParams 1280x720 !=
    640x360; _GlobalMipBias (-1.00,0.50) != (0,1))`.
  - Logs: `.scratch/mirror-params-review/probe-{fixed,legacy}.player.log`.
- `python3 -I tools/check-privacy.py`: clean.
- Not re-run: the genk10 ×1.5 cost bench. The lane's figures are flat (main +0.005 ms, GPU −0.005, GC 4.3 KB both), and
  the added work is about 30 `SetGlobal*` calls per offscreen pass.

## Follow-ups (not fixed)

1. **Stage `SeeThroughClip` / `RoomSceneryClip`.** Classic stage draws (spoils, picker, loading showcase) still run
   `SeeThroughClip`, which reads `_FfxuSceneryBounds` and `_ffxu_see_from` through screen UV.
   - Before B204 the screen UV used the last camera's `_ScaledScreenParams`; now it uses the atlas size.
   - In a 2D room with side fill (21:9), a stage cell near the atlas edge could be clipped where the full screen would
     not be. Previously it was clipped wherever the stale screen size put it.
   - The stages already zero `_ffxu_see_from` in `BeginStudioGlobals`. Zeroing `_FfxuSceneryBounds` the same way (or
     drawing with `_FfxuWaterMirror = 1`) would make stages immune.
   - Pre-existing class, not introduced here; worth a look in a 21:9 2D room with the results screen open.
2. **Full-atlas screen params.** Stages that draw several cells into one atlas (spoils, portraits, picker) set
   `_ScreenParams` to the atlas size, not the cell viewport. That is right for `GetNormalizedScreenSpaceUV` against the
   bound target, and nothing in these shaders needs the cell size. Noted only.
3. **No per-draw time.** `OffscreenCameraGlobals.Perspective` reads `Time.time` and `deltaTime` once per call; drawers
   that loop (FireScreenProbe tiles, spoils cells) build `Params` per tile, at small CPU cost. If a cost lane wants it,
   hoist the time vectors out of `Resolved`.
4. **No-op argument.** `--size=WxH` after `--` is not a player argument (`xleft.sh --size` is). My probe passed it
   harmlessly; the headless default is already 1280×720.

## Left in `.scratch/`

- `.scratch/mirror-params-review/`: check and test logs, sweep log, both probe player logs (708 KB).
- `.scratch/sweep/`: this sweep's report and pictures.
- Both boxes cleaned (`clean --all` for `mirror-params-review` on x-left 291 MB and x-boss 329 MB).
