review ssao-normals: land with follow-ups
223df280

# B124 ssao-normals: review (Opus, high)

Reviewed `lane/ssao-normals` at 223df280 after merging `ffxu-dev` (ebb2931c, no conflicts). SSAO really draws now: the
depth-only source plus High normal reconstruction picks up every opaque shader, including the seven procedural flora
shaders drawn at AfterRenderingOpaques. AO is never drawn over UI, and Classic stays off and bit-exact. Moving the
water to URP's shared `_CameraDepthTexture` is sound. Two real bugs were found, and both are fixed here with one
commit each.

## Findings and fixes

1. **2D layer depth-normals faced away from the camera** (fixed in 9c6617a9). In `FfxuEncodeDepthNormal`
   (`ClassicSurface.hlsl`), the `FFX_LAYER` branch wrote `normalize(-UNITY_MATRIX_V[2].xyz)`. Row 2 of the view
   matrix is the camera's +z, which points back toward the viewer, so the minus sign gave every 2D layer (backdrops,
   projected layers) a normal pointing into the scene. URP's `GetViewForwardDir()` is `-V[2]` for that reason. No
   picture shows it today, because SSAO uses `Source: Depth` and never reads `_CameraNormalsTexture`. The
   `DepthNormals` pass exists so that any later feature reading normals gets correct ones, and with the sign wrong a
   layer would be lit or occluded from behind. The sign is now dropped. New EditMode test:
   `AmbientOcclusionTests.LayerDepthNormalFacesTheCamera`.
2. **The battle target pick could read an unwritten depth texture under MSAA** (fixed in 5a1b16a8). The lane set
   `PC_RPAsset m_RequireDepthTexture` from 1 to 0. Before that, every camera copied depth. Under MSAA,
   `BattleTargetOutline`'s ID pass cannot read the multisampled `activeDepthTexture`, so it falls back to
   `resources.cameraDepthTexture`. URP still creates that handle (it `IsValid()`), but nothing copies into it unless
   a pass asks for depth. With MSAA 2×/4× on, AO off and the water Classic or absent, the occlusion test in the pick ID
   pass compared against undefined pooled memory. The pass now calls
   `ConfigureInput(ScriptableRenderPassInput.Depth)` only while it picks under MSAA, so no other frame pays for a
   copy. A run of the old player (`--aa=msaa4 --ao=off --water=classic`, part1-click) still passed (465×256 ID read,
   actors 20 and 21 in box). The pooled texture happened to hold usable data, so the bug never showed in a picture;
   the read was still undefined behaviour. The fixed player passes the same run (see Checks).

No other bugs were found. Notes on what was checked:

- **DepthNormals in all 16 shaders.** Each pass copies its `DepthOnly` sibling's `Cull`, alpha cut (`_ALPHATEST` /
  `clip`), `SeeThroughClip` and skinning or cloth vertex path, so silhouettes match the colour pass.
  `FfxuEncodeDepthNormal` writes world-space normals, which is what URP 17's `_CameraNormalsTexture` holds, and
  packs them octahedrally under `_GBUFFER_NORMALS_OCT`. It falls back to a `ddx/ddy` face normal when the mesh has
  none, and it flips any normal facing away from the camera (`dot(n, viewDir) < 0`). Cull Off floors, leaves and
  cloth, mirrored (negative-scale) meshes and the B116 high-detail models therefore can never write an inverted
  normal. The one branch that skipped this flip was the 2D layer, which had the wrong sign (fix 1). Under MSAA, URP
  resolves its DepthNormals target the same way as depth. The upscaler paths render at internal resolution
  before the upscale, as SSAO does. The `ClassicMap`
  DepthNormals pass has 64 variants (5 local toggles × `_GBUFFER_NORMALS_OCT`). That costs build time only.
- **Settings row and Classic.** The Ambient occlusion row calls `OptionsPanel.ApplyGraphics` →
  `AmbientOcclusionRuntime.Apply`, a public `ScriptableRendererFeature.SetActive` (no per-frame work, no
  allocation). F7 goes through `OnLookChanged` → `ApplyGraphics`, both ways. The saved value persists
  (`UserSettingsPersistsAndOverridesAmbientOcclusion`), and Classic forces the feature off
  (`RuntimeApplyTogglesRendererFeatureAndClassicForcesItOff`). The row reads "Off (Classic look)" and is disabled
  in Classic. The cost run below toggles SSAO live four times in a running room (`SetActive`, the same call the row
  makes). Main-thread p99 stays at or under 3.01 ms in every pass, so a toggle shows no hitch. A toggle allocates no
  render textures: URP's RenderGraph pools the SSAO targets. The sweep below confirms Classic is unchanged.

## Depth-reader audit (who reads scene depth, and is it there?)

| Reader | Reads | Remastered, AO on | AO off, dry room | Classic | Verdict |
|---|---|---|---|---|---|
| SSAO | `_CameraDepthTexture` | requests Depth itself (`ConfigureInput`) | feature inactive | forced off | ok |
| Water Clear + SSR (`Water.hlsl`) | `SampleSceneDepth` | `requiresDepthOption = On` while Remastered water shows; copy at AfterSkybox, so flora drawn at AfterRenderingOpaques is in it | same (water asks for itself) | water Classic, no read | ok |
| Mirror camera (water reflection) | none | SSAO off around `SubmitRenderRequest`, depth option Off | same | n/a | ok |
| GroundShadowView | `activeDepthTexture` (attachment) | unaffected | unaffected | unaffected | ok |
| Footprints | `activeDepthTexture` | unaffected | unaffected | unaffected | ok |
| FireReplacement (incl. intro campfire) ×2 | `activeDepthTexture` | unaffected | unaffected | unaffected | ok |
| UnderwaterRuntime | `activeDepthTexture` | unaffected | unaffected | unaffected | ok |
| FallingWaterRuntime | `activeDepthTexture` | unaffected | unaffected | unaffected | ok |
| HorizonFillPass, RoomSideFill (B120 skirt) | `activeDepthTexture` | unaffected | unaffected | unaffected | ok |
| FloraBatch, FoliageGrass (contact) | `activeDepthTexture` | unaffected | unaffected | unaffected | ok |
| PyreSmoke, EffectRenderPasses | `activeDepthTexture` | unaffected | unaffected | unaffected | ok |
| See-through circle (`SeeThroughClip`) | no depth read (screen-space circle) | n/a | n/a | n/a | ok |
| BattleTargetOutline ID pass, no MSAA | `activeDepthTexture` | unaffected | unaffected | unaffected | ok |
| BattleTargetOutline ID pass, MSAA | `cameraDepthTexture` | copied (SSAO asks) | **was not copied** → fixed in 5a1b16a8 | AA forced Off, attachment path | fixed |
| FxSandbox camera | none | post off | post off | post off | ok |

When nothing needs depth (Classic, or a dry room with AO off and no MSAA pick), no copy runs, so the lane's goal
holds. B127 water-2 also edits `WaterRuntime.cs`. This lane's only change there is `SyncCameraDepth(bool)` plus
the removed `DepthCopyPass`, which is a small surface to merge.

## Pictures (x-left windowed, Remastered, AO on/off, rooms not in the report)

`review-shots/`: on, off and an 8× diff per room, plus one `sheet_*.jpg` per room. The mean RGB difference between
on and off is on a 0-255 scale.

| Room | Kind | mean RGB on vs off | Notes |
|---|---|---|---|
| mcyt02 (save 57) | dark interior | 2.428 | 35.4% of pixels change by more than 1. Corners and floor contact, characters grounded |
| djyt01 (save 46) | dark interior | 2.318 | Temple recesses darker, no halos at the door edges |
| bika00 (save 62) | bright outdoor | 1.926 | Rocks and tent bases grounded. Sky untouched |
| mihn03 (save 34) | bright outdoor | 0.072 | Open highroad, almost nothing to occlude |
| kami00 (save 51) | far scenery skirt (B120) | 0.058 | Sky area diff 0.002. No dark rim on the skirt or the horizon |
| slik11 Echuilles battle (b12:9-1-0) | battle | 0.017 | Battle menu box diff 0. CTB column mean 0.09: AO never drawn over UI or effects |

No halos at depth edges, no dark rims against the sky, and nothing drawn over UI. The look never changes much: the
strongest room is a soft 2.4/255 average. Self-test PASS. GPU during the picture run: others 0.9% on average and
2.4% at most, over 18 samples.

## Checks

- `tools/unity.sh check`: `FFXU compile ok` (rv-check2.log, with both fixes).
- `tools/unity.sh test EditMode 'AmbientOcclusionTests|Water|ShadowRule|Footprint|SeeThrough|RealDataIsolation'`:
  before the fixes 1895 total / 1888 passed / 0 failed / 7 skipped. After 9c6617a9: 1897 / 1890 / 0 / 7, including
  the new `LayerDepthNormalFacesTheCamera` (rv-test.log, rv-test2.log; the filter matches broadly).
- **Cost, x-left `--exclusive`** (RX 5700 XT, 1861×1024 Vulkan, bsil00 on save 7, Remastered, 25 s per pass,
  alternating Off/On/Off/On, about 7000 frames each; rv-cost.log). All values in ms, mean (p95 / p99):

  | State | main-thread work | render thread | GPU |
  |---|---|---|---|
  | Off, pass 1 | 2.184 (2.598 / 3.009) | 1.065 (1.303 / 1.436) | 2.430 (3.631 / 3.660) |
  | On, pass 1 | 2.161 (2.569 / 2.954) | 1.142 (1.392 / 1.496) | 2.535 (3.219 / 3.783) |
  | Off, pass 2 | 2.172 (2.547 / 2.883) | 1.066 (1.308 / 1.416) | 2.428 (3.634 / 3.663) |
  | On, pass 2 | 2.163 (2.571 / 2.926) | 1.146 (1.399 / 1.497) | 2.539 (3.239 / 3.801) |

  AO On costs **+0.108 ms GPU** on the mean (+0.13 at p99), +0.079 ms on the render thread, and nothing on the main
  thread (−0.016). This matches the lane's +0.103. GPU p95 is lower with AO on; the GPU distribution is bimodal in
  this room, so p95 falls between the two clusters. GPU during the run: others 0.4% on average and 1.0% at most
  (gnome-shell), over 48 samples; GPU busy 62%; shader clock 800-2020 MHz.
- `tools/xleft.sh sweep 7 15 27` (Classic, player synced from 9c6617a9): 3/3 self-checks PASS, 3 exact map/update
  matches, 3/3 within 12/255, median / worst mean RGB 6.897 / 9.202 (7: 9.202, 15: 6.897, 27: 6.667). The lane got
  6.897 / 9.289, so Classic is unchanged (rv-sweep.log).
- MSAA target pick with fix 2 (x-boss hidden, player synced from 5a1b16a8, `--devsave=7 --battle=6,0,0
  --party=010004ff02030506 --look=remastered --aa=msaa4 --ao=off --water=classic
  --selftest-battle-ux=part1-click`): PASS. ID check 320×180 with 5 reads, actors 20 and 21 in box, hover picked
  21, first click aimed, second click confirmed and ran (rv-pick-after.log). The same run on the unfixed player
  (x-left) also passed (rv-pick-before.log), as fix 2 explains.

## Follow-ups (not blocking)

- **`BattlePortraits.DrawCell` throws `ArgumentNullException` (material null)** over and over in battles: 120 and 308
  times in two review battle runs. This is pre-existing and not lane code, but it is per-frame log and exception
  cost.
- `SsaoSelfTest` sets URP's private `m_Settings` by reflection (the tune grid only). Under IL2CPP stripping, the
  field may be gone, and the grid then quietly skips. The diagnostic should say so, or the code should use
  `[Preserve]`/`link.xml`. Shipping code does not use reflection.
- `AmbientOcclusionSettings.TryParse` accepts `--ao=low` and `--ao=high`, and both mean On. Either drop them or
  wire them to sample count or downsample.
- The review pictures pinned `--look=remastered`. The Classic stills come from the sweep (bit-exact), not from
  side-by-side shots.
- The `ClassicMap` DepthNormals pass adds 64 shader variants (build time only, no runtime cost).
- Nothing reads `_CameraNormalsTexture` yet. If a later feature switches SSAO to `Source: DepthNormals`, check the
  layer normal again (fix 1) and measure the extra prepass (the lane measured +0.04-0.05 ms).
