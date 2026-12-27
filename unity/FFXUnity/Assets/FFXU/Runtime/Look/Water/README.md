# Water (lane R11)

The game's water in the Remastered look: you can see through it to the floor by depth, and it shows real reflections
of the boardwalk, huts, palms, characters and sky, rippled by the game's own normal maps and strongest at grazing
angles. This answers the owner's request of 2026-12-06 at the Kilika dock: "we should be able to see through the water
more in general" and "the water should show some actual reflections like it would irl". Classic keeps the game's
water exactly. Nothing here reads the game's files. The look shades with the textures the game's own water material
already has (its two textures, two normal maps and its reflection cube) and with the camera's own depth and colour.

**Settings › Graphics › Water:** Classic, Clear, or Clear with reflections (the default in Remastered).
The row is read every frame, so a change shows on the next frame. Reflections on or off is this row's choice
between Clear and Clear with reflections. Lane B127 removed R11's second row, "Reflection quality" (Low drew the mirror
at a quarter size). Low cost no less than High on x-left: the second camera's own work dominates, and an empty mirror
already costs most of it. Under the Classic look (F7, or `--look=classic`) the game's water draws as before, whatever
the row says. Command line, for the run:
- `--water=classic|clear|reflections`;
- `--water-quality=low|high` (the gallery's Low: a quarter-size mirror that also leaves out parts under 4 pixels);
- for the gallery: `--water-reflect=planar|ssr`, `--water-clarity=default|clearer`, and `--water-sea=balanced|deep|bright` (lane B142);
- `--water-debug=floor|reflection` draws the share of the floor or the share of the reflection as grey;
- `--water-f0=F` sets the reflectance looking straight down (0.04).

## Survey: what the game's water is made of

The survey read every water material (`PhyreWaterShader`, `PhyreWaveShader`) in the shared import cache, with its
switches, its mesh bounds, whether it is level, and the opaque parts below it. The sizes are the import's units; the
game's units are ten times larger (`--selftest-water` logs the plane in those: the Kilika dock's 2575×2388 at y 4.1).
Luca's own rooms (`luca00`, `luca01`, `luca06`) hold no water: the harbour is `lchb02` and `lchb05`. It found no `CubeMapSampler`
texture in any of them: the cube is the map's own `tex/reflection*.dds`, bound when the room loads.
The rooms with water that the checks reached by room code: `ptkl01`, `bsil00`, `bsil01`, `lchb05`, `klyt00` (the game's
mirrored land: 2 parts, hidden while the mirror drew until lane B296) and `mcyt00`.

| Place | Map | Water | Floor modelled | The game's own mirror |
| --- | --- | --- | --- | --- |
| Kilika dock (the owner's view) | `ptkl01` | refraction + texture; layered sheets 1257×1267 (y −49..0 and −8..0) and a top sheet 257×239 at y 0 | little: the harbour floor near the boardwalk only | none |
| Kilika port, other views | `ptkl02/06/13/16` | the same layered ocean, 2403×2439 | little | none |
| Kilika woods, river | `klyt00` | texture water at y 1, 105×146 | 3 parts below | yes: three river parts are the land turned upside down (mirrored share 0.91-1.00) |
| Kilika woods, road | `klyt01` | refraction + texture, 1186×1269 | yes | none |
| Besaid beach and lagoon | `bsil00` | a refraction lagoon at y 0, 331×298; the open sea is a cylinder 603×603 (not level) | 13 parts below the lagoon | none |
| Besaid, by the falls | `bsil01` | refraction, 658×711 | yes | none |
| Luca harbour (`lchb` is Luca's prefix in the room graph) | `lchb02`, `lchb05` | `lchb05`: one flat sheet, 295×288 and 642×613; `lchb02`: 295×288 at y −2 | partly | none |
| Macalania, the road over the lake | `mcyt00` | flat at y −73, 1784×1203: the lake far below the path | yes (the lake floor) | none |
| Lake Macalania | `maca00/02/03` | no water material: the lake is ice there. `maca04` (the lake bottom) has one sheet, seen from above it | n/a | none |
| Besaid falls battle | `bsil05_a` | water at y −9 | yes | none |
| Underwater battle | `cdsp00_a` | refraction at y 30 (seen from below) | n/a | none |
| Gagazet pools | `mtgz06/07` | small pools | yes | none |
| Domes and skies | `lchb08` | water shaders on domes or cylinders (not level) | n/a | none: Clear only, no mirror |
| S.S. Liki, Luca harbour | `slik00`, `lchb18` | a level sea or harbour sheet beside non-level domes | n/a | none; the level sheet gets the planar mirror |
| Sin — Near Airship | `sins00` | no `PhyreWaterShader` (2D-only painted room, 19 layers); the water and clouds on Sin's back are 3D FXDR field effects (`fp/tex/trxtex_0..31`) around y 0. Lane B352 stopped `RebuiltRoom`'s `FfxuRoomFloor` from writing walk-mesh depth into `activeDepthTexture`, fixing both the harsh walk-mesh cutout edges and the exposed sky/Airship background behind clipped FXDR water/clouds (same class fixed across 12 rebuilt 2D rooms: `sins00`, `mtgz03`, `znkd12`, `znkd13`, `bvyt01–04`, `azit00/05/07`, `djyt05`) | n/a (2D room) | none |
| Sin — Sea of Sorrow | `sins02` | 2 `PhyreWaterShader` materials (`Znkd08_Water_01/03a`), 13 sloping channel meshes across y −4.2..+5.1 (import units; −42..+51 world) | yes | none |
| Sin — interior & tower | `sins03`, `sins04`, `sins05`, `sins06`, `sins07` | no `PhyreWaterShader` / `PhyreWaveShader` materials | n/a | none |

The game's water: two scrolling textures, two scrolling normal maps that tilt the reflection cube, a specular term,
and with `REFRACTION_ENABLED` a premultiplied layer drawn after the transparent queue (3800) that shifts the picture
behind by the normals. It does not see into the water by depth and has no real reflection, only the room's cube.

## How it works

`WaterRuntime` finds the room's water materials (`FFXU/Classic/Water`) and turns on their local keyword
`FFXU_WATER_CLEAR` in Remastered. `ClassicSurface.hlsl` then calls `FfxuWater` (`Water.hlsl`) instead of the classic
water path. With the keyword off the classic path is the same code as before, byte for byte.

1. **The game's water.** It is worked out exactly as the classic path does: textures, scroll, normal maps, cube, fog
   and colour curve. The layer keeps the game's blend (`_WaterClarity.w`):
   - 0: premultiplied refraction;
   - 1: by alpha;
   - 2: any other.

   With the other two terms at 0 the output equals the classic one.
2. **Real reflections.** The mirror replaces the cube's highlight where it covers. Its share is rough-water Schlick
   Fresnel (`WaterRules.RoughFresnel`, lane B142) evaluated on the wave-perturbed normal so front wave slopes keep deep
   ocean colour while crests catch reflections, capped below 1 at grazing angles. The game's two normal maps ripple it in
   view space (camera-yaw invariant), stretched vertically over open-sea distances so clouds break up into shimmering wave
   bands instead of flat smears. Reflections fade cleanly with room fog (`WaterRules.FogFactor`), with distance
   (`WaterRules.DistanceFade`, full strength on nearby docks/cliffs), and with vertex alpha on alpha-blended sheets.
   On open-sea rooms whose ocean splits into a level inner disk and a non-level outer sea cylinder (`swin02`, `slik00`,
   `bsil00`, `lchb01/02`, `ptkl02/06/13/16`, `cdsp02`, `bsil05_a`; lane B164), `WaterRules.IsOuterSea` tags the outer
   surround (`_WaterOuterSea`) and includes its footprint in mirror culling and visibility; `Water.hlsl` evaluates its
   Fresnel, wave ripple and distance fade on the virtual horizontal sea plane (`OuterSeaPlaneDepth`,
   `OuterSeaHorizonFade`) and keeps `SrcAlpha` output alpha equal to `c.a` so inner and outer sheets blend to the horizon
   with no visible ring or halo. Any other non-level outer water keeps `FeatheredBounds`/`SheetEdgeFade`.
3. **The floor by depth.** The camera's depth behind the water gives the length of water the view ray crosses. That
   length is measured at the refracted pixel, or at the straight one if the bent sample lands in front of the water.
   - The floor shows through by Beer-Lambert, `Most × exp(−path / Length) × (1 − Fresnel)`, with Length 30 units
     (3 m; the clearer step 6 m).
   - What lies deeper takes the hue of the game's own water colour.
   - Past 900 units, or with the sky behind, there is no floor: the game's look stays, and it fades in over the last
     fifth so no edge shows.

**The colour copy** (`_CameraOpaqueTexture`, lane grass-cull). The game's refraction, the floor by depth and the screen
reflections read the opaque picture, which URP copies for them. `ClassicWater.shader` is the only shader that reads it, in
both looks, so `StateView3D.SyncColourCopy` asks for the copy only while the shown map has a water material
(`ClassicLibrary.Asset.HasWater`), or once any other model has made one (`ClassicLibrary.WaterOffMap`; none is known to).
A new shader that reads the scene's colour must be counted there: `ColourCopyTests` fails until it is.

The rules are in `WaterRules` (EditMode tests: `WaterRulesTests`). The shader does the same arithmetic per pixel.

### The reflection method, and why

- **Planar mirror (chosen).** An in-RenderGraph pass (`WaterRuntime.MirrorPass`, lane B201) on `ClassicCamera` draws
  the room mirrored about the room's main water plane (`WaterRules.FindPlane`) at `RenderPassEvent.BeforeRendering`,
  before URP's main camera passes.
  - It draws at half of the view's size (a quarter with `--water-quality=low`).
  - It uses an oblique near plane on the water, per-command-buffer inverted culling, and sets the full URP per-camera
    shader globals for the mirror target through `OffscreenCameraGlobals` (lane B204); URP's
    `SetupRenderGraphCameraProperties` restores camera variables, matrices and time and `DrawObjectsPass` restores
    `_ScaleBiasRt` and `_AlphaToMaskAvailable` for the main camera afterwards.
  - It draws no SSAO, no shadows and no post effects.
  - The 2D layers and the water itself are left out (`_FfxuWaterMirror`).
  - Every other `OffscreenCameraGlobals` caller (stages, portraits, loading view, fire probe, map) wraps its draws
    in `OffscreenRoomClip.Begin`/`End`, which turns `_FfxuSceneryBounds` and `_ffxu_see_from` off and gives them back
    (lane B207); a census test in `OffscreenStageTests` holds every caller to it.

  It shows what the eye cannot see: the underside of the boardwalk, characters facing away, the sky behind. That is
  what makes a dock look like a real dock. It is drawn only while the eye is above the plane and the water is in
  view, and the water uses it only within 8 units of the plane. Water at other heights keeps the cube.
- **Screen-space (`--water-reflect=ssr`, for comparison).** A 20-step march over the depth buffer. It can only
  reflect what is already on screen, so a dock's posts lose their tops at the screen's edge and characters seen from
  behind reflect their backs. Where it finds nothing, the cube stays.
- **The game's own mirror.** In Kilika woods' river (`klyt00`) the game draws the land a second time, upside down
  under the water. While the planar mirror is on, those parts are hidden so nothing is doubled; they come back with
  Clear, Classic or F7. The test is lane B65's `FloraUnderwater.MirroredShare`: a part is the game's mirror at 0.6 or
  more.

### Skipping the mirror where the water is hidden (lane B127)

One rule for every room, with no per-room list:
- **The test.** After the world camera's opaque pass, `WaterVisibility.shader` fills a 128×72 grid. Each cell reads
  the scene's depth and marks 1 where the view ray meets the water plane inside one of the room's level sheets before
  it meets the scene. A deck, a floor or a wall in front of the water hides it. The grid comes back by
  `AsyncGPUReadback`, a frame or two late.
- **Hysteresis** (`WaterRules.NextVisibility`). A share of seen cells at or above `MinScreenCoverage` shows the mirror at
  once. Only 8 results in a row under half of that hide it; a share in between keeps the state.
- **Coming back.** A camera cut (`WaterRules.CameraCut`) starts the state over as shown. A mirror that starts again
  after being hidden fades in over 0.25 s (`WaterRules.Fade`), so it is never stale or black.
- **The mirror's view.** The mirror camera culls only the part of the view the water covers: its culling matrix is
  narrowed to the water's screen rectangle plus a margin (`WaterRules.ScreenRect`, `CullingFor`).
- **What the mirror leaves out.** On both qualities, it leaves out parts made only of water and parts wholly under
  the water. With `--water-quality=low` it also leaves out parts smaller than 4 pixels in its own picture
  (`WaterRules.MirrorSkips`).

Flags:
- `--water-vis=off` turns the test off;
- `--water-low-cull=PX` sets Low's pixel size;
- `--water-census=S` turns the room's camera a full circle over S seconds, once with the test off and once on. It
  logs the mirror frames, the frames skipped as hidden and the mirror's main-thread work for each pass.

Gallery, pictures, clips and cost: see `.scratch/water/REPORT.md` and the choice gallery linked there.

## Checks

`--selftest-water` (dev builds, the Remastered look) reaches the room (a save, then the falls check's
`--falling-water-walk` or `--battle`) and checks the following:
- the room's water materials and plane are found;
- Classic leaves no Remastered keyword, no mirror, and the game's mirrored parts shown;
- Clear sets the keyword;
- Clear with reflections draws the mirror each frame and keeps the game's mirrored parts drawn (B296; `--water-hide-baked`
  hides them as before);
- F7's Classic gives everything back the next frame;
- at ×1, ×2 and ×4 the mirror is drawn on every frame;
- Classic looks the same after the mirror has drawn as before it. The first picture is taken while no mirror was ever
  drawn in the run (the mirror is held from the start); then the mirror draws, the view is held at one moment, and the
  Classic picture is compared with the first, 16×16 block by block: more than 4 % of the blocks moved by over 32/255
  fails, and so does an inverted culling left behind. This is the check the lane lacked when the mirror's inverted
  culling stayed on for the main camera and every one-sided face vanished, Classic included, while every state check
  passed;
- the mirror's URP camera globals are its own (lane B204): one frame of the reflections step reads back, on the GPU,
  `_ScaledScreenParams`, `_ScreenParams`, `_ProjectionParams.xy`, `_GlobalMipBias`, `unity_OrthoParams.w` and
  `_ZBufferParams.zw` right after `MirrorPass` (a 4×1 probe, `WaterVisibility.shader` pass 4) and fails on the main
  camera's values: at render scale 50% with FSR 1 the old pass read `_ScreenParams` 1280×720 and mip bias −1 for a
  640×360 mirror.

Further flags:
- `--water-shots=DIR` keeps a still of each option, and with `--water-clip=S`, S seconds of 60 fps frames.
- `--water-cost=S` measures each option uncapped: main-thread work minus its waits, the render thread and the GPU,
  mean, p95 and p99.
- `--water-cam=fx,fy,fz,ax,ay,az` places the camera (the log prints where the game's camera is and the plane's centre,
  to place one). Several cameras, separated by `;`: the first gives every option's still, each further one only the
  game's water and the planar mirror (`<option>-cam2.png`), to look for a view.
- `--water-warp=MAP` jumps to that room first, as the room graph does, by map number (`104`) or by room code, looked up
  in the room graph's catalogue (`lchb05`, Luca's Number 5 Dock; `klyt00`, the Kilika woods river; `ptkl01`, Kilika
  Port — use `--devsave=7 --water-warp=ptkl01`, as `--devsave=71` loads `bvyt04` / Bevelle rather than Kilika Port).
- With `--look=classic` and `--water-shots=DIR` the check only takes `DIR/look-classic.png`: the game's whole Classic
  look at that place and camera, for the survey's pairs.
- `--water-shots-hold` holds the drawn view at its current snapshot before the stills, so before/after pictures compare the same
  moment (lane B204).
- `--mirror-legacy-globals` (dev builds) sets only the mirror's matrices and eye, as before lane B204, for A/B runs: with
  `--render-scale=0.5 --upscaler=fsr1` the globals check above fails.

## Lua

Nothing is exposed to Lua. The look is a material keyword, an in-RenderGraph mirror pass and per-pixel shading, and the setting is a
normal Settings row; no game setting reaches Lua on `ffxu-dev` today (`ffxu.settings` is the mod's own table; `ffxu`
has `state`, `ui`, `request.speed|pause|quick_save`). A mod that wants the look (for example Clear without the mirror in
a room of its own) needs a setter there, such as `ffxu.request.water("clear")`: that belongs to the Lua API lane, which
owns `ModHost`.

## The game's baked reflection stays under the mirror (lane B296)

Before B296, the planar mirror hid the game's own upside-down land (`WaterRules.IsBakedReflection`). From the game's
steep cameras, the mirror is only about F0 strong (4%). It also cannot see what the artists painted in. At the bika00
oasis, the ledge stands between the water and the palms, so the palms' reflection was lost.

`WaterRules.HidesBakedReflection` now keeps the baked copy drawn under every look. The water fades it by its own
reflection share, so at grazing views the mirror takes over without a double. `--water-hide-baked` keeps the old rule
for A/B checks. `WaterRuntime.Sync` is the only place that hides the copy, and only through that rule.
