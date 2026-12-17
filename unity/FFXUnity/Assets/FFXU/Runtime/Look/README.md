# Looks: reusable picture effects

FFXU's own full-screen and material effects, built as parts another feature can pick up. Nothing here reads the
game's files: every pattern is computed. Namespace `FFXU.Runtime.Looks` (`Look` already names the snapshot's
look data).

| Part | Folder | What it is |
| --- | --- | --- |
| Caustics | `Caustics/` | An animated field of light through rippling water: a function, a texture, an HLSL include |
| Blur-from-mask | `MaskedBlur/` | A blur whose radius varies per pixel with any mask texture |
| Caustic glass | `CausticGlass/` | The two together: moving frosted water glass over a picture |
| Look passes | `LookPasses.cs` | The full-screen passes that are on this frame; the world camera enqueues them |
| Test view | `LookTest.cs` | `--look-test=...`: pictures and costs (dev builds) |
| Live look | `LiveLook/` | The one Classic / Remastered state: F7, Settings › Graphics › Look, `--look=` (lane B67) |
| Water | `Water/` | The game's water, clear by depth and with real (planar mirror) reflections, Remastered only (lane R11) |
| Ambient occlusion | `AmbientOcclusion/` | URP SSAO (`Source: DepthNormals`, after opaques, Remastered only): Settings › Graphics › Ambient occlusion, `--ao=on\|off` (lane B124; on/off only: `low`/`high` are refused with a warning since B130) |
| Model detail | `ModelDetail/` | Smooth hands (Loop subdivision, default On) and experimental high-detail field models (`c10x`) (lanes B90, B116) |

## Ambient occlusion: diagonal stripe check (B513)

`StableSSAO.shader` is URP's persistent SSAO shader resource in `UniversalRenderPipelineGlobalSettings`.
Keep `PC_Renderer` on `InterleavedGradient` for its tap radii and static sampling. Only the noise call inside
URP's `PickSamplePoint` is replaced. For each tap, every sliding 4×4 window covers 16 equally spaced phases.
The steps (4,7) modulo 16 keep the pattern's harmonics at a quarter cycle per pixel or higher on at least
one axis, where the existing bilateral blur strongly attenuates them on smooth surfaces. Offsets depend on
the tap, never the frame. URP supplies the estimator and every blur/composite pass. On URP upgrades check
the noise call and pass order against the package, then run `AmbientOcclusionTests` and the picture probe.

For an unscaled 1861×1024 Vulkan picture use `tools/test-box.sh (not published) --host test-box run --fresh --timeout 120
--size 1861x1024 --api vulkan -- --mute --assume-focus --devsave=7 --look=remastered --shadows=high
--ao=on --high-detail-field-models=on --selftest-model-detail --md-actors=c001 --md-views=face
--md-face-dist=5.8 --md-shots=probe --md-prefix=probe`. Fetch `<stamp>/data/probe` and run
`python3 -I tools/check-ao-stripes.py --crop 798 690 209 177 .scratch/testbox/probe/probe-c001-face.png`.
Repeat with `--ao=off` as a control. Check framing: this is the cheek below the eye on screen left, not
an edge or hair. The limit is 0.12/255 sine amplitude at the known 9.69-render-pixel period, not a test
for arbitrary noise. Check that shading under the hair and nose is still present with AO on.

## Caustics

`CausticsField` holds a wave table and a clock. The water surface is six sine waves in two layers; light
refracted through it lands at `p + focus x gradient(height)`, and the brightness is the inverse of that map's area
change, which is closed-form for sines (one `sin` per wave). Where the map folds, the light gathers into thin,
connected, branching filaments that open into bright sheets, as on the floor of a pool. A Voronoi cell-edge net
was tried and dropped: its lines have one width and it lit more than half the field.

Three ways to use one field:

- **A texture:** `new CausticsTexture(field, width, height, highPrecision, mips, updateRate, wrap)`, then
  `texture.Update()` once a frame. R8, or R16 with `highPrecision`. `updateRate` 0 draws every frame.
  `texture.MinStep = n` redraws only once the pattern has moved `n` of the texture's pixels (by `field.Pace`,
  the fastest wave's speed) or the settings have changed; the caustic glass sets it to one pixel of the picture.
- **Inline in a shader:** `#include "Assets/FFXU/Runtime/Look/Caustics/Caustics.hlsl"`, call
  `Caustics(uv, _CausticsTone.w)`, and set the uniforms with `field.Apply(material)`, `Apply(block)` or
  `ApplyGlobal()`. `Apply` puts the clock into each wave's phase (wrapped to one turn, so the GPU's sines get
  small arguments), and `_CausticsTone.w` is 0: the time argument is seconds on from the applied clock.
- **On the CPU:** `field.Evaluate(uv, time)`, the same arithmetic as the shader.

`CausticsSettings`:

| Setting | Default | Meaning |
| --- | --- | --- |
| `Scale` | 2 | Wave cycles across the field's height: larger is a finer net |
| `Speed` | 1 | Time scale; 1 is a calm pool |
| `Sharpness` | 0.5 | 0 soft glows to 1 hairlines (filament width 0.6 to 0.03) |
| `Brightness`, `Contrast` | 1, 1 | Gain, then an exponent, on the result |
| `Distortion` | 1 | How far a slow warp bends the net out of shape |
| `Focus` | 1.2 | How strongly the surface gathers light: higher folds more of the field into filaments |
| `Layer1Angle`, `Layer1Drift` | 35°, 0.02 | The first layer's drift: direction and field heights a second |
| `Layer2Scale`, `Layer2Weight` | 1.83, 0.8 | The second layer relative to the first |
| `Layer2Angle`, `Layer2Drift` | 140°, 0.035 | The second layer's own drift |
| `Aspect` | 1 | Width over height of the area covered, so cells stay round |
| `Seed` | 1 | Picks the waves' directions, lengths and phases |
| `Tileable` | off | Whole cycles across the field, for a texture that repeats |

The clock runs on unscaled real time (`field.Tick()`, once a frame however many callers), so it moves while the
game is paused and is the same at 30 and 240 frames a second. It wraps every 1024 field seconds; every wave's
angular speed is a whole multiple of 2π/1024, so the wrap is exact.

## Blur-from-mask

```csharp
MaskedBlur.Record(graph, source, mask, settings, destination);       // into a texture of yours
var blurred = MaskedBlur.Record(graph, source, mask, settings);      // into a new one shaped like the source
```

The source is halved into a pyramid once (dual Kawase, up to seven small textures, about a third of the source's
pixels in all). The last pass reads, per pixel, the two levels around the radius its mask value asks for, each
through a bicubic filter, and mixes them by variance. The radius changes continuously across the picture.
`mask` may be `TextureHandle.nullHandle` for a plain blur at the maximum radius. The source may be any texture:
where the device cannot draw into its format (a compressed still), the pyramid takes a plain one of the same kind. Recording uses only raster
passes and pooled pass data. The pyramid is only as deep as the largest radius needs (`MaskedBlur.LevelsFor`):
four levels for a radius of 12 at 1080 lines.

`MaskedBlurPass` is the same as a `ScriptableRenderPass` over a camera's picture (`Settings`, `Mask`, and an
optional `Source` to show a still in the camera's place). `MaskedBlurFeature` wraps it as a renderer feature with
a mask texture set in the inspector.

`MaskedBlurSettings` (sizes are pixels of a 1080-line picture and scale with the source's height):

| Setting | Default | Meaning |
| --- | --- | --- |
| `MinRadius`, `MaxRadius` | 0, 12 | The blur where the mask asks for none and for all: a Gaussian sigma. A thin sharp streak in a blurred picture shows the picture's fine texture as a row of dots; a minimum of about 4 avoids that |
| `MaskContrast`, `MaskBias` | 1, 0 | `(mask - 0.5) x contrast + 0.5 + bias`, clamped |
| `Polarity` | `BrightIsSharp` | Or `BrightIsBlurred` |
| `MaskScale`, `MaskOffset` | 1, 0 | The mask's UV from the picture's |
| `MaskChannel` | red | Weights of the mask's channels |
| `Tint`, `Brightness`, `Saturation` | white, 1, 1 | Colour of the result (`Tint` in linear light: `.linear` of a colour as seen) |
| `Light` | black | Light added where the mask is bright (linear light) |
| `Refraction` | 0 (off) | How far the mask's slope bends the view; the slope is read over 3 pixels either way, whatever the mask's size |
| `Chromatic` | 0 (off) | How much further red bends, and blue less |
| `ShowAmount` | off | Shows the blur amount as grey, for tuning a mask |
| `PyramidRadius` | 0 | While anything is blurred, the pyramid is built for at least this radius, so a fade keeps one set of passes; `Faded` sets it |

`settings.Faded(t)` gives the settings at a strength of 0 (the source unchanged, no pyramid built) to 1.

## Examples

A full-screen water-glass transition, eased in over 200 ms:

```csharp
var glass = new CausticGlass { Strength = 0 };   // (a new glass is at full strength)
LookPasses.Add(glass.Pass);                       // the world camera enqueues it
// each frame:
glass.Strength = Mathf.Clamp01(glass.Strength + Time.unscaledDeltaTime / 0.2f);
glass.Update(Screen.width, Screen.height);
// when done:
LookPasses.Remove(glass.Pass); glass.Dispose();
```

Caustics projected onto a floor, in a material's shader:

```hlsl
#include "Assets/FFXU/Runtime/Look/Caustics/Caustics.hlsl"
// ... in the fragment function, with the world position of the pixel:
float light = Caustics(positionWS.xz * 0.25, _CausticsTone.w);
color.rgb += light * _CausticsColor.rgb * saturate(normalWS.y);
```

with `field.Tick(); field.ApplyGlobal();` once a frame from C# (the include's uniforms are not per-material
values, so setting them for every shader is the form that works with the SRP batcher; one field a frame).

## Test view

Dev builds only. `--look-test=caustic-glass|caustics|amount|off`, over the world, or over a drawn test card with
`--no-game` or `--look-card`. See `LookTest.cs` for `--look-json`, `--look-polarity`, `--look-clock`,
`--look-shot`, `--look-parity` and `--look-bench`.

## Caustic glass

`CausticGlass` owns a field, its texture and a `MaskedBlurPass`; `Look` is a `CausticGlassLook` (the caustics'
settings, the blur's, and the mask's height in lines of a 1080-line picture, 432 by default) and `Strength` fades
it. `CausticGlassLook.Default` is frosted water glass with bright = sharp: scale 1.5, speed 0.35, sharpness 0.35,
blur 4 to 12, and a trace of light on the filaments. `look.ToJson()` and `CausticGlassLook.FromJson(json, fallback)`
carry a look as text.

## Menu background and the Developer page

`MenuBackgroundSettings` holds what shows behind the Esc menu: `Mode` (`Glass`, the default; `Blur`; `Dim`) and
the glass's look. The look is the built-in default until it is changed (`Custom`), so a better default later
reaches everyone who never tuned it. For one run: `--menu-background=glass|blur|dim`,
`--menu-glass-polarity=sharp|blurred`, `--menu-glass=JSON`.

`DeveloperPage` (`Runtime/DeveloperPage.cs`) is the list of rows of the options' Developer page, shown only in
dev builds (`DeveloperPage.Available`). Any feature adds a row with one call:

```csharp
DeveloperPage.Toggle("Physics", "Show colliders", () => show, v => show = v);
DeveloperPage.Number("Physics", "Gravity", () => g, v => g = v, min: 0, max: 20, step: .5f, unit: " m/s²");
DeveloperPage.Choice("Physics", "Solver", names, () => solver, v => solver = v);
DeveloperPage.Button("Physics", "Reset the scene", "Reset", ResetScene);
```

`CausticGlassDeveloperRows.Register(() => settings.MenuBackground, save)` adds the glass's rows: polarity, minimum
and maximum blur, the caustics' scale, speed, sharpness and contrast, refraction, chromatic offset, tint, light,
"Reset to defaults" and "Copy as JSON" (the look on one line in the log and on the clipboard).

In the Esc menu (`UI/PcMenuBackdrop.cs`): Interface has "Menu background", and a dev build's options end with
the Developer page. Glass opens exactly as Blur does (the captured still, the world camera resting), so the frame
the menu opens on does the same work whatever the background; from the frame after, the camera draws the held
frame with the glass, and the still fades away over 200 ms on unscaled time. Closing eases the glass out over
the same time. On a page whose settings change the picture (Display, Graphics) the glass steps aside. A device
that cannot run the glass gets Blur. The glass is darkened and cooled in its own pass as the still is by its
tint, under a lighter dim.

## Costs

Measured on the test box (Radeon RX 5700 XT, Vulkan, a window of 1861 x 1024, which is 92% of 1080p's pixels) at
Besaid with the game held, by `--look-test=caustic-glass --look-bench=4`, 2026-12-04. Times at 1080p are those
times 1.09 (by pixel count).

| What | GPU time | Frame time |
| --- | --- | --- |
| The blur, default look (4 levels), once | 0.43 ms (0.47 ms at 1080p) | +0.58 to +0.81 ms (three runs) |
| The caustics, 512 x 512, one draw | about 0.006 ms | too small to measure |
| The glass's own caustics (745 x 410), redrawn or held | 0.003 to 0.017 ms apart | 0.02 to 0.22 ms apart |

- The lane's goal of 0.35 ms of GPU time for the blur is not met: the full-size blur costs 0.43 ms of GPU time
  and 0.58 to 0.81 ms of frame time. The half-size variant below met it on the GPU and lost on the frame; why
  its extra pass costs the frame so much is not known.
- Frame rate with the glass on: 169 to 181 frames a second, against 196 to 203 with it off.
- The frame time a pass adds is more than its GPU time: each of the blur's five passes also costs both CPU
  threads (0.07 ms each for the five together).
- A variant that made the blurred picture at half size, then showed it at full size, took less GPU time (0.31 ms)
  and more frame time (+0.83 to +1.04 ms) on the same box, so it was dropped: frame time is what is seen.
- With a redraw only once the pattern has moved a pixel, the glass's caustics were drawn on 37% of frames at 178
  frames a second. That was with the pace taken from the single waves; it now counts the faster beats between
  them too, and the texture is redrawn on 57% of frames at 169 frames a second.
- Allocation: the blur and the caustics add none that can be measured. Bytes allocated per frame, with the look
  off, on, and repeated 9 and 17 times, follow one line in frame time (other threads allocate by the clock) to
  within 8 bytes.

### Behind the Esc menu

The menu's own bench (`--selftest-pc-menu-bench --devsave=7`) on the same box, the game held, 2026-12-04. Vulkan at
1920 x 1080 (6 runs for each background), OpenGL at 1861 x 1011 (2 runs each; it reports no GPU time).

| Menu open, idle | Glass | Blur | Menu closed, game held |
| --- | --- | --- | --- |
| Vulkan: frame time | 2.76 to 2.98 ms (335 to 362 fps) | 1.00 to 1.18 ms | 2.59 to 2.88 ms |
| Vulkan: GPU time | 1.84 to 1.94 ms | 0.32 ms | 1.58 ms |
| OpenGL: frame time | 4.55 to 4.73 ms (211 to 220 fps) | 1.82 to 1.94 ms | 4.40 to 4.60 ms |

- Glass costs what the world's own frame costs plus the blur: 1.7 ms a frame more than Blur on Vulkan and 2.8 ms
  on OpenGL, because Blur rests the world camera and Glass keeps it drawing. Resting the camera under the glass
  (the blur over a still) was not built: the frame rate holds without it.
- The bench's gate on opening (the menu's own share of the open frame, 1 ms): a warm open passed 8 of 8 for
  Glass and 8 of 8 for Blur. A cold open passed 4 of 8 for Glass and 6 of 8 for Blur: when it fails, for either
  background, 4 ms of the open frame are in the late-update scripts and rendering stays at 1 ms. That spike is
  not the glass's (it does nothing on the open frame) and is in the project's backlog.
- With the glass starting on the open frame instead of after the still, a warm open passed 6 of 10.

## Live look (Classic / Remastered)

`LiveLook` is the whole game's look. `LiveLook.Classic` is true while the game's own picture is drawn (what the
developer-save sweep measures); every remaster feature reads it each frame or listens to `LiveLook.Changed`.

- **Who sets it.** F7 (`FfxuAction.LookToggle`, fixed and kept from the game), the Settings › Graphics row "Look", and
  at start the saved `UserSettings.ClassicLook`. `--look=classic` or `--look=remastered` pins it for the run: F7 and the
  row do nothing (the row says "(command line)"), so the sweep can't be switched by accident. Pressing F7 shows a ~2 s
  status toast at the top centre ("Look: Remastered" / "Look: Classic", or "(set by the command line)" when pinned;
  `Runtime/UI/LookToast.cs`); the Settings row shows the look itself and does not raise the toast.
- **Pinned Classic** (`LiveLook.ClassicOnly`) builds nothing of the Remastered look, exactly as before the switch
  existed: no foliage copies, no shadow casters or receive flags, no underwater runtime, no flora atlas.
- **A switchable run** keeps both looks resident, so the frame of the press is already the other look and builds
  nothing: the room's foliage is built for the Remastered setting and only handed back (`FoliageRuntime.Apply(false)`),
  materials keep their shadow receive flag and renderers their caster mode (with the `FFXU_SHADOWS` keyword off they
  change nothing drawn), and the runtime copy of the pipeline asset is made at start.

What each feature does on a switch:

| Feature | On F7 |
| --- | --- |
| Foliage and flora (wind, moss, grass, bushes, sea plants) | Materials and meshes swapped back and forth; grass and flora passes stop drawing |
| Shadows | Quality Off/Low/High re-applied the same frame; Off restores the pipeline's 8 shadow fields |
| Anti-aliasing | Post pass removed or added, MSAA samples on the pipeline copy and camera re-applied |
| Ground blobs | Drawn in Classic (and Remastered with Shadows Off), read per frame |
| Underwater | The look snaps off or on (no ease); the game's overlay draws come back with the rebuilt capture |
| Water (clear, reflections) | The water materials' Remastered keyword cleared or set, the mirror stops, the game's mirrored land shown again: the next frame |
| Recreated effects (footprints, pyreflies, fire) | Handed back at the press: running ones killed, taken events forgotten so the game's own draws return |
| Dream filter, battle shatter | The screen passes' look is read per frame |
| Ragdolls | A KO'd fighter lying as a ragdoll is handed back to the game's pose |
| Item pickups | Toasts in Remastered, the game's window in Classic (from the next pickup) |
| Battle UI colours (tabs, Sensor, Overdrive screens) | USS class switched at the next render |
| Results and field-menu backdrops | Read per frame |
| Render scale and upscaler | Not part of the look (the player's display choice in both looks) |

Nothing waits for a room load. The self-check and costs: `docs/dev-tools.md`, "Live look check".

