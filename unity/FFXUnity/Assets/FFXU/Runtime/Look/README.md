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

## Caustics

`CausticsField` holds a wave table and a clock. The water surface is six sine waves in two layers; light
refracted through it lands at `p + focus x gradient(height)`, and the brightness is the inverse of that map's area
change, which is closed-form for sines (one `sin` per wave). Where the map folds, the light gathers into thin,
connected, branching filaments that open into bright sheets, as on the floor of a pool. A Voronoi cell-edge net
was tried and dropped: its lines have one width and it lit more than half the field.

Three ways to use one field:

- **A texture:** `new CausticsTexture(field, width, height, highPrecision, mips, updateRate, wrap)`, then
  `texture.Update()` once a frame. R8, or R16 with `highPrecision`. `updateRate` 0 draws every frame.
- **Inline in a shader:** `#include "Assets/FFXU/Runtime/Look/Caustics/Caustics.hlsl"`, call
  `Caustics(uv, _CausticsTone.w)`, and set the uniforms with `field.Apply(material)`, `Apply(block)` or
  `ApplyGlobal()`.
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
`mask` may be `TextureHandle.nullHandle` for a plain blur at the maximum radius. Recording uses only raster
passes and pooled pass data.

`MaskedBlurPass` is the same as a `ScriptableRenderPass` over a camera's picture (`Settings`, `Mask`, and an
optional `Source` to show a still in the camera's place). `MaskedBlurFeature` wraps it as a renderer feature with
a mask texture set in the inspector.

`MaskedBlurSettings` (sizes are pixels of a 1080-line picture and scale with the source's height):

| Setting | Default | Meaning |
| --- | --- | --- |
| `MinRadius`, `MaxRadius` | 0, 12 | The blur where the mask asks for none and for all: a Gaussian sigma |
| `MaskContrast`, `MaskBias` | 1, 0 | `(mask - 0.5) x contrast + 0.5 + bias`, clamped |
| `Polarity` | `BrightIsSharp` | Or `BrightIsBlurred` |
| `MaskScale`, `MaskOffset` | 1, 0 | The mask's UV from the picture's |
| `MaskChannel` | red | Weights of the mask's channels |
| `Tint`, `Brightness`, `Saturation` | white, 1, 1 | Colour of the result |
| `Light` | black | Light added where the mask is bright |
| `Refraction` | 0 (off) | How far the mask's slope bends the view |
| `Chromatic` | 0 (off) | How much further red bends, and blue less |
| `ShowAmount` | off | Shows the blur amount as grey, for tuning a mask |

`settings.Faded(t)` gives the settings at a strength of 0 (the source unchanged, no pyramid built) to 1.

## Examples

A full-screen water-glass transition, eased in over 200 ms:

```csharp
var glass = new CausticGlass();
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

with `field.Tick(); field.Apply(material);` once a frame from C#.

## Test view

Dev builds only. `--look-test=caustic-glass|caustics|amount|off`, over the world, or over a drawn test card with
`--no-game` or `--look-card`. See `LookTest.cs` for `--look-json`, `--look-polarity`, `--look-clock`,
`--look-shot`, `--look-parity` and `--look-bench`.

## Costs

Not measured yet.
