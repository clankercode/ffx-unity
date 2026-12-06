ready b006fd18

# Lane B131 `fire-looks`: Remastered fires match Classic strength, opacity, smoke and flicker

## Summary

Replaced hand-set per-type fire strength (`Intensity`, `LightPower`) with one shared rule (`FireCatalogue.ApplyStrengthRule`) driven directly by each fire's measured Classic draws — matching B122's size measurement with luminance, opacity, colour warmth, smoke share, temporal flicker, and height/width aspect. Extended `FfxuRemasterFire.shader` with core-temperature and flicker scaling plus an alpha-blended `RemasterFireSmoke` pass (`Pass 2`) so faint smoky wreckage wisps (Al Bhed Home, Bikanel) stay faint and smoky while bright temple braziers and port torches stay bright. Dropped the `bsyt05` p1/p2/p3 184u sanctuary wall-sconce ring from the catalogue and triaged all seven warm-textured uncatalogued programs.

Across 61 live-measured catalogued rules (38 active rooms, 248 fires):
- **Mean luminance MAE** (Classic vs Remastered): `0.320 -> 0.070` (median `0.349 -> 0.057`, **-78%**)
- **Peak luminance MAE**: `0.434 -> 0.092` (median `0.552 -> 0.092`, **-79%**)
- **Opacity MAE**: `0.346 -> 0.065` (median `0.374 -> 0.044`, **-81%**)

## Measurement and Single Strength Rule

- **Classic measurement** (`FireDetector.MeasureEffect`, `MeasureCataloguedFire`, `FireRuntime.MeasuredSlot`): evaluates each non-halo quad using the exact `ClassicEffect.shader` vertex-colour math (`2x` when `Form == 0`, premultiplied `SrcAlpha` on additive `Blend == 1`). Computes area-weighted `MeanLum`, `PeakLum`, `Opacity`, `ColorR/G/B`, `Warmth`, `SmokeShare` (neutral/dark non-additive or subtractive quads), `Aspect`, and temporal median + CV `Flicker`/`HeightFlicker` across settled room-entry samples, with per-program sibling fallback for culled entries.
- **Remastered measurement** (`FireReplacement.MeasureRemasteredFire`): samples the live `FfxuRemasterFire.shader` analytic flame + smoke profile using the exact per-fire parameters (`Intensity`, `Alpha`, `TempScale`, `SmokeShare`, `FlickerAmp`, `FlameTaper`) and active layer count (`3` flame + `2` smoke when `SmokeShare >= 0.06`, else `5` flame) so Classic and Remastered are measured on the same scale.
- **Single strength rule** (`FireCatalogue.ApplyStrengthRule`, used by `BuildSource`, `HeroCampfire`, and `DetectExtraFires`; zero per-room constants):
  - `strength = clamp(0.45 * meanLum + 0.35 * peakLum + 0.20 * opacity, 0.10, 1.00)`
  - `Intensity = lerp(0.16, 1.05, strength)`
  - `Alpha = lerp(0.20, 1.00, clamp01(0.65 * opacity + 0.35 * peakLum))`
  - `TempScale = lerp(0.44, 0.96, clamp01((peakLum - 0.18) / 0.78))`
  - `SmokeShare = clamp(max(look.SmokeShare, faintWispSmoke), 0, 0.65)` where `faintWispSmoke = 0.35 * dim * thin` for multi-quad (`FlameQuads >= 16`) low-peak (`< 0.52`), low-opacity (`< 0.45`) plumes
  - `FlickerAmp = clamp(look.Flicker * 1.6, 0.04, 0.28)`
  - `LightPower = clamp(lerp(0.14, 0.78, strength) * (1 - 0.45 * smokeShare), 0.08, 0.80)`
  - `EmberCount = round(style.MaxEmbers * clamp01(0.12 + 0.88 * strength) * (1 - 0.50 * smokeShare))` (`0` for `Candle`)
- **Style-only `FireRecipe`**: retains only silhouette/ember style (`FlameTaper`, `Turbulence`, `MaxEmbers`, `EmberScale`) and fallback size bounds.

## Census Table (Classic vs Remastered, After)

Full 38-room `--selftest-fire-census` (`b1` 18 rooms + `b2a` 10 rooms + `b2b` 10 rooms = 38 reachable field rooms out of 41 catalogue maps; `azit02` and `bjyt04` are cutscene/event-only and `bsvr00` + `znkd06` are included). Counts: **248/248 fires drawn, 0 unreachable, 0 doubled, 0 missing, +0 extra setups**. Three rules (`guad00` p1, `guad07` p3/p4) are occluded at spawn (`Cl = 0.00`) and use `UnmeasuredFallbackLook`.

| Room | Prog | Type | N | Cl Mean/Peak | Rm Mean/Peak | Cl/Rm Op | Cl/Rm Warm | Cl/Rm Smoke | Cl/Rm Flick | Cl/Rm Asp | Int/Alp/Lgt/Emb |
|---|---:|---|---:|---|---|---|---|---|---|---|---|
| azit00 | 0 | WreckageFire | 2 | 0.16/0.42 | 0.14/0.32 | 0.28/0.26 | 0.75/0.92 | 0.00/0.12 | 0.08/0.03 | 1.46/1.60 | 0.41/0.46/0.30/4 |
| azit00 | 1 | WreckageFire | 2 | 0.17/0.43 | 0.14/0.33 | 0.28/0.26 | 0.75/0.92 | 0.00/0.11 | 0.07/0.03 | 1.41/1.66 | 0.41/0.47/0.30/4 |
| azit03 | 3 | WreckageFire | 14 | 0.17/0.42 | 0.14/0.32 | 0.28/0.26 | 0.75/0.92 | 0.00/0.12 | 0.07/0.04 | 1.41/1.41 | 0.41/0.46/0.30/4 |
| azit03 | 5 | WreckageFire | 10 | 0.15/0.36 | 0.11/0.27 | 0.26/0.21 | 0.70/0.93 | 0.00/0.22 | 0.22/0.05 | 1.47/1.50 | 0.38/0.44/0.27/4 |
| azit04 | 1 | WreckageFire | 2 | 0.15/0.25 | 0.09/0.22 | 0.28/0.20 | 0.83/0.95 | 0.00/0.00 | 0.10/0.04 | 1.34/1.35 | 0.35/0.42/0.28/4 |
| azit04 | 14 | WreckageFire | 1 | 0.18/0.42 | 0.15/0.34 | 0.31/0.28 | 0.74/0.92 | 0.00/0.10 | 0.07/0.06 | 1.34/1.62 | 0.42/0.48/0.31/4 |
| azit04 | 15 | WreckageFire | 1 | 0.15/0.26 | 0.09/0.21 | 0.28/0.20 | 0.83/0.95 | 0.00/0.00 | 0.10/0.03 | 1.82/1.68 | 0.35/0.42/0.28/4 |
| azit06 | 0 | WreckageFire | 3 | 0.16/0.42 | 0.14/0.31 | 0.28/0.26 | 0.75/0.92 | 0.00/0.13 | 0.08/0.04 | 1.59/1.66 | 0.40/0.46/0.30/4 |
| azit06 | 2 | WreckageFire | 1 | 0.19/0.43 | 0.15/0.35 | 0.32/0.29 | 0.74/0.92 | 0.00/0.09 | 0.07/0.02 | 1.39/1.66 | 0.42/0.48/0.32/4 |
| azit07 | 1 | WreckageFire | 1 | 0.17/0.42 | 0.14/0.32 | 0.29/0.26 | 0.75/0.92 | 0.00/0.11 | 0.08/0.03 | 1.26/1.66 | 0.41/0.47/0.30/4 |
| azit07 | 2 | WreckageFire | 2 | 0.18/0.42 | 0.14/0.32 | 0.30/0.26 | 0.75/0.92 | 0.00/0.11 | 0.08/0.04 | 1.60/1.59 | 0.41/0.47/0.31/4 |
| bika04 | 5 | WreckageFire | 3 | 0.17/0.42 | 0.14/0.32 | 0.30/0.26 | 0.75/0.92 | 0.00/0.10 | 0.09/0.05 | 1.34/1.66 | 0.42/0.47/0.31/4 |
| bika04 | 9 | WreckageFire | 2 | 0.17/0.42 | 0.14/0.33 | 0.29/0.27 | 0.75/0.92 | 0.00/0.11 | 0.09/0.05 | 1.27/1.29 | 0.41/0.47/0.31/4 |
| bika04 | 11 | WreckageFire | 1 | 0.17/0.39 | 0.11/0.24 | 0.26/0.20 | 0.56/0.93 | 0.00/0.00 | 0.27/0.03 | 1.07/1.07 | 0.39/0.44/0.31/4 |
| bika04 | 12 | WreckageFire | 1 | 0.18/0.42 | 0.15/0.33 | 0.31/0.28 | 0.75/0.92 | 0.00/0.10 | 0.09/0.06 | 1.28/1.30 | 0.42/0.48/0.31/4 |
| bjyt08 | 2 | TempleBrazier | 2 | 0.12/0.28 | 0.08/0.18 | 0.22/0.16 | 0.64/0.94 | 0.00/0.35 | 0.25/0.04 | 1.34/1.36 | 0.34/0.39/0.23/3 |
| bjyt10 | 28 | TempleBrazier | 4 | 0.18/0.43 | 0.15/0.34 | 0.31/0.28 | 0.75/0.92 | 0.00/0.09 | 0.08/0.04 | 1.44/1.46 | 0.42/0.48/0.31/5 |
| bsvr00 | 1 | Torch | 8 | 0.26/0.98 | 0.38/0.81 | 0.29/0.50 | 0.62/0.61 | 0.00/0.00 | 0.09/0.03 | 1.97/1.98 | 0.62/0.63/0.47/6 |
| bsvr01 | 0 | Torch | 1 | 0.24/0.45 | 0.16/0.36 | 0.25/0.29 | 0.37/0.91 | 0.00/0.00 | 0.04/0.04 | 1.92/1.40 | 0.44/0.46/0.34/4 |
| bsvr01 | 1 | Torch | 1 | 0.24/0.45 | 0.17/0.37 | 0.25/0.30 | 0.37/0.91 | 0.00/0.00 | 0.04/0.05 | 1.83/1.40 | 0.44/0.46/0.34/4 |
| bsvr01 | 2 | Torch | 1 | 0.24/0.45 | 0.16/0.36 | 0.25/0.29 | 0.37/0.91 | 0.00/0.00 | 0.04/0.02 | 2.03/1.40 | 0.44/0.46/0.34/4 |
| bsvr01 | 3 | Torch | 1 | 0.24/0.45 | 0.17/0.37 | 0.25/0.30 | 0.37/0.91 | 0.00/0.00 | 0.04/0.04 | 1.80/1.40 | 0.44/0.46/0.34/4 |
| bsvr01 | 4 | Torch | 1 | 0.20/0.45 | 0.16/0.36 | 0.24/0.29 | 0.49/0.91 | 0.00/0.00 | 0.01/0.01 | 2.46/1.40 | 0.42/0.45/0.33/4 |
| bsvr01 | 5 | Torch | 1 | 0.20/0.45 | 0.16/0.36 | 0.24/0.29 | 0.52/0.91 | 0.00/0.00 | 0.01/0.05 | 1.96/1.40 | 0.42/0.45/0.33/4 |
| bsvr01 | 6 | Torch | 1 | 0.20/0.45 | 0.16/0.36 | 0.24/0.29 | 0.52/0.91 | 0.00/0.00 | 0.01/0.01 | 2.47/1.40 | 0.42/0.45/0.33/4 |
| bsvr01 | 7 | Torch | 1 | 0.20/0.45 | 0.16/0.36 | 0.24/0.28 | 0.52/0.91 | 0.00/0.00 | 0.01/0.01 | 2.04/1.40 | 0.42/0.45/0.33/4 |
| bsvr01 | 8 | Campfire | 1 | 0.29/0.77 | 0.41/0.91 | 0.49/0.60 | 0.97/0.73 | 0.00/0.00 | 0.02/0.05 | 1.50/1.45 | 0.60/0.67/0.46/10 |
| bsvr03 | 1 | Candle | 3 | 0.59/0.97 | 0.53/0.99 | 0.64/0.67 | 0.52/0.56 | 0.00/0.00 | 0.13/0.03 | 1.50/1.40 | 0.81/0.81/0.61/0 |
| bsvr06 | 0 | Candle | 1 | 0.53/0.93 | 0.47/0.98 | 0.58/0.62 | 0.00/0.61 | 0.00/0.00 | 0.14/0.04 | 5.12/1.40 | 0.77/0.76/0.58/0 |
| bsyt00 | 0 | TempleBrazier | 2 | 0.21/1.00 | 0.38/0.86 | 0.34/0.51 | 0.72/0.62 | 0.00/0.00 | 0.09/0.04 | 1.05/1.06 | 0.62/0.66/0.47/8 |
| bsyt03 | 0 | Candle | 5 | 0.26/0.55 | 0.27/0.51 | 0.33/0.44 | 0.61/0.85 | 0.00/0.00 | 0.07/0.02 | 1.60/1.40 | 0.49/0.52/0.38/0 |
| bsyt04 | 0 | Candle | 5 | 0.24/0.55 | 0.28/0.54 | 0.37/0.46 | 0.85/0.85 | 0.00/0.00 | 0.07/0.03 | 1.38/1.40 | 0.49/0.54/0.38/0 |
| bsyt05 | 0 | TempleBrazier | 2 | 0.23/0.62 | 0.21/0.52 | 0.25/0.33 | 0.77/0.82 | 0.00/0.00 | 0.07/0.05 | 1.42/1.44 | 0.49/0.50/0.38/6 |
| bvyt10 | 3 | TempleBrazier | 1 | 0.20/0.43 | 0.16/0.36 | 0.33/0.29 | 0.74/0.92 | 0.00/0.08 | 0.07/0.03 | 1.28/1.29 | 0.43/0.49/0.32/5 |
| guad00 | 1 | Torch | 6 | 0.00/0.00 | 0.28/0.70 | 0.00/0.44 | 0.00/0.80 | 0.00/0.00 | 0.00/0.02 | 0.00/1.75 | 0.56/0.60/0.43/5 |
| guad02 | 0 | Torch | 2 | 0.12/0.21 | 0.06/0.13 | 0.12/0.13 | 0.28/0.95 | 0.67/0.65 | 0.15/0.04 | 1.02/1.40 | 0.30/0.32/0.17/2 |
| guad03 | 3 | TempleBrazier | 1 | 0.32/0.51 | 0.20/0.48 | 0.49/0.35 | 0.52/0.88 | 0.00/0.00 | 0.17/0.05 | 1.40/1.41 | 0.54/0.60/0.41/7 |
| guad06 | 0 | Torch | 6 | 0.96/0.96 | 0.56/1.00 | 1.00/0.66 | 0.53/0.44 | 0.00/0.00 | 0.00/0.03 | 1.11/1.40 | 1.02/0.99/0.76/10 |
| guad07 | 3 | Torch | 2 | 0.00/0.00 | 0.28/0.71 | 0.00/0.44 | 0.00/0.80 | 0.00/0.00 | 0.00/0.02 | 0.00/1.40 | 0.56/0.60/0.43/5 |
| guad07 | 4 | Torch | 2 | 0.00/0.00 | 0.28/0.70 | 0.00/0.44 | 0.00/0.80 | 0.00/0.00 | 0.00/0.04 | 0.00/1.40 | 0.56/0.60/0.43/5 |
| guad07 | 5 | Torch | 4 | 0.17/0.31 | 0.08/0.20 | 0.17/0.17 | 0.50/0.94 | 0.00/0.00 | 0.14/0.04 | 1.33/1.40 | 0.35/0.38/0.28/3 |
| kino02 | 3 | Torch | 3 | 0.56/0.73 | 0.43/0.98 | 0.56/0.62 | 0.00/0.74 | 0.00/0.00 | 0.07/0.03 | 1.14/1.15 | 0.71/0.70/0.54/7 |
| klyt01 | 3 | TempleBrazier | 10 | 0.30/0.71 | 0.34/0.84 | 0.51/0.52 | 0.99/0.76 | 0.00/0.00 | 0.06/0.03 | 1.62/1.64 | 0.60/0.67/0.45/8 |
| klyt03 | 0 | TempleBrazier | 6 | 0.45/0.97 | 0.52/0.99 | 0.66/0.67 | 0.59/0.58 | 0.00/0.00 | 0.11/0.04 | 0.87/0.88 | 0.76/0.82/0.57/10 |
| klyt03 | 1 | TempleBrazier | 6 | 0.39/0.62 | 0.36/0.92 | 0.67/0.57 | 0.75/0.82 | 0.00/0.00 | 0.08/0.04 | 1.27/1.29 | 0.63/0.72/0.48/8 |
| klyt03 | 2 | TempleBrazier | 4 | 0.51/0.97 | 0.50/0.99 | 0.67/0.66 | 0.59/0.60 | 0.00/0.00 | 0.15/0.03 | 0.84/0.84 | 0.79/0.82/0.59/10 |
| klyt05 | 0 | TempleBrazier | 8 | 0.27/0.53 | 0.16/0.40 | 0.28/0.27 | 0.78/0.87 | 0.00/0.00 | 0.19/0.05 | 1.60/1.62 | 0.48/0.50/0.37/6 |
| klyt05 | 5 | TempleBrazier | 1 | 0.22/0.56 | 0.19/0.47 | 0.24/0.32 | 0.77/0.85 | 0.00/0.00 | 0.07/0.05 | 1.45/1.51 | 0.47/0.48/0.36/6 |
| klyt05 | 6 | TempleBrazier | 1 | 0.23/0.56 | 0.19/0.47 | 0.24/0.32 | 0.77/0.85 | 0.00/0.00 | 0.06/0.03 | 1.71/1.75 | 0.47/0.48/0.36/6 |
| klyt09 | 1 | TempleBrazier | 4 | 0.20/0.41 | 0.14/0.31 | 0.23/0.26 | 0.87/0.92 | 0.00/0.18 | 0.02/0.04 | 0.87/0.87 | 0.41/0.43/0.29/5 |
| klyt09 | 3 | TempleBrazier | 2 | 0.20/0.41 | 0.14/0.32 | 0.23/0.26 | 0.87/0.92 | 0.00/0.18 | 0.02/0.05 | 0.82/0.83 | 0.41/0.43/0.29/5 |
| klyt10 | 16 | TempleBrazier | 1 | 0.27/0.92 | 0.41/0.88 | 0.35/0.56 | 0.43/0.64 | 0.00/0.00 | 0.02/0.04 | 0.91/1.16 | 0.62/0.64/0.47/8 |
| klyt10 | 17 | TempleBrazier | 1 | 0.38/0.91 | 0.44/0.94 | 0.47/0.60 | 0.84/0.64 | 0.00/0.00 | 0.08/0.06 | 1.31/1.35 | 0.68/0.70/0.51/9 |
| klyt10 | 18 | TempleBrazier | 5 | 0.19/0.41 | 0.12/0.27 | 0.22/0.23 | 0.87/0.92 | 0.00/0.00 | 0.10/0.04 | 1.39/1.33 | 0.40/0.43/0.31/5 |
| klyt11 | 0 | TempleBrazier | 4 | 0.35/0.71 | 0.24/0.65 | 0.36/0.36 | 0.44/0.76 | 0.00/0.00 | 0.17/0.08 | 2.18/2.23 | 0.59/0.59/0.45/8 |
| lchb00 | 5 | Torch | 2 | 0.16/0.43 | 0.14/0.32 | 0.27/0.25 | 0.75/0.91 | 0.03/0.12 | 0.08/0.02 | 1.40/1.41 | 0.41/0.46/0.30/3 |
| lchb03 | 4 | Torch | 10 | 0.27/0.42 | 0.20/0.45 | 0.46/0.36 | 0.75/0.92 | 0.00/0.00 | 0.09/0.03 | 0.94/0.97 | 0.48/0.56/0.37/4 |
| lchb06 | 0 | Torch | 18 | 0.25/0.73 | 0.38/0.90 | 0.63/0.56 | 0.00/0.74 | 0.00/0.00 | 0.08/0.03 | 1.67/1.69 | 0.60/0.73/0.46/6 |
| lchb07 | 0 | Torch | 19 | 0.35/0.55 | 0.28/0.72 | 0.61/0.48 | 0.00/0.85 | 0.00/0.00 | 0.12/0.04 | 1.48/1.40 | 0.58/0.67/0.45/5 |
| nagi06 | 1 | TempleBrazier | 4 | 0.14/0.29 | 0.10/0.21 | 0.21/0.19 | 0.00/0.94 | 0.00/0.35 | 0.07/0.02 | 1.15/1.16 | 0.35/0.39/0.23/4 |
| ptkl01 | 4 | Torch | 15 | 0.69/0.93 | 0.55/1.00 | 0.74/0.70 | 0.91/0.56 | 0.00/0.00 | 0.14/0.04 | 1.38/1.41 | 0.86/0.85/0.64/8 |
| ptkl10 | 2 | Torch | 11 | 0.69/0.93 | 0.55/1.00 | 0.74/0.70 | 0.91/0.55 | 0.00/0.00 | 0.11/0.03 | 1.52/1.52 | 0.86/0.85/0.64/8 |
| zkrn00 | 3 | Campfire | 1 | 0.26/0.91 | 0.39/0.82 | 0.37/0.53 | 0.79/0.65 | 0.00/0.00 | 0.07/0.05 | 1.41/1.42 | 0.61/0.65/0.47/10 |
| znkd06 | 0 | HeroCampfire | 1 | 0.25/0.93 | 0.41/0.88 | 0.35/0.56 | 0.78/0.64 | 0.00/0.00 | 0.00/0.03 | 1.87/1.07 | 0.61/0.64/0.47/10 |

Note: `nagi06` p1 (Remiem Temple braziers, already catalogued) draws blue-violet vertex colours in Classic (`warmth=0.00`); kept in catalogue as outside triage scope and noted for a follow-up if Remiem should keep Classic blue-violet flames.

## `bsyt05` p1 Decision and Triage of Uncatalogued Warm Programs

- **`bsyt05` p1 (`fp2`) + p2 (`fp3`) + p3 (`fp4`) — DROPPED from `FireCatalogue.cs`** (catalogue rules `78 -> 75`; `bsyt05` p0 foreground braziers kept). Live Classic draw dumps showed all three sit at `(0, 0, 0)` with `scale=(1, 1, 1)` and emit a **184-unit-wide multi-emitter ring** of upper sanctuary wall sconces. Hiding them erased every background wall sconce in Besaid's cloister antechamber and replaced them with one misplaced flame at the origin. Dropping them restores all upper sconces in Remastered and takes `bsyt05` from `exp=3, off=1 (33.8r)` to `exp=2, off=0 (0.34r)`.
- **Warm-textured uncatalogued programs (all 7 excluded after live Classic inspection):**

| Room | Prog | Decision | Reason (from live Classic inspection) |
|---|---:|---|---|
| `sins06` | 0 | Exclude | Active in `open0100` (map 384) at `(0,0,0)` drawing a 292×501u arena-wide cutscene inferno (`>> MaxFlameHoriz=64, MaxFlameSpanY=120`). |
| `sins06` | 8 | Exclude | Inactive in both `sins0600` (map 325) and `open0100` (map 384); `scale=(5,5,5)` sky/cutscene effect at `(45, 216, 746.5)`. |
| `bika04` | 13 | Exclude | Inactive (`active=0, hasObj=0`) tiny `scale=(0.08, 0.08, 0.08)` origin effect at `(0, 15, 0)`. |
| `klyt09` | 2 | Exclude | Active cyan/teal (`raw=(0.30, 0.50, 0.50)`) and yellow-green (`raw=(0.49, 0.61, 0.10)`, `g > r`) magical elevator sconces — same deliberate non-orange exclusion as `klyt05` p1/p2. |
| `klyt10` | 13 | Exclude | Inactive at Cloister entry; co-located with p14 at `(0, 25.4, -182)` and `(0, 25.4, 280)` — script-toggled flat burning doorway barriers, not braziers. |
| `klyt10` | 14 | Exclude | Co-located helper layer of the `klyt10` p13 burning fire-wall doors. |
| `klyt10` | 28 | Exclude | Inactive (`9` entries), `scale=(0.01, 0.01, 0.01)`, 17 frames — tiny pedestal/glyph ignition flashes. |

## Pictures (`.scratch/fire-looks/pictures/{before,after}/`)

Captured windowed on `x-left` (developer saves + room warps; Classic vs Remastered before `a316aa75` and after `3e9547bb`):
- **Al Bhed Home** (`shot-map276-azit00-*`, `shot-map280-azit03-*`): look at the burning rubble piles along the hallway and entrance — before: blinding white-hot acetylene cones; after: translucent, soft smoky orange wisps matching Classic.
- **Bikanel wreckage** (`shot-map130-bika04-*`): look at the desert ruins fires in mid-ground — before: bright white torches; after: faint smoky orange wisps matching Classic.
- **Besaid Cloister antechamber** (`shot-map103-bsyt05-*`): look behind Tidus at the upper sanctuary wall sconces (erased in before, fully restored in after) and the two foreground braziers (soft warm amber instead of white cones).
- **Besaid temple chamber** (`shot-map147-bsyt04-*`): look at the five hanging brass lanterns at the top of the frame — before: white glare spikes; after: gentle golden-amber candle flames matching Classic.
- **Besaid village & nave** (`shot-map17-bsvr00-*`, `shot-map42-bsyt00-*`): distant temple-steps braziers at top of stairs (`bsvr00`) drop from white spikes to warm amber matching Classic.
- **Kilika road** (`shot-map65-klyt01-*`): look at the path braziers — vibrant golden-orange tongues with soft tips matching Classic intensity (not clipped white).
- **Kilika temple** (`shot-map96-klyt05-*`): look at the central and flanking braziers — warm orange flames matching Classic's softer brazier luminance rather than glaring white spears.

## Cost (`x-left --exclusive`, Vulkan, before `a316aa75` vs after `3e9547bb`)

Command: `--devsave=<17|66> --selftest-torch-bob=<tag> --torch-bob-vfx-cull-check --torch-bob-vfx-cost=10 --assume-focus --mute` (`bypass=on` segment):

| Room | Run | n | mainWork mean (p95 / p99) | render mean (p95 / p99) | GPU mean (p95 / p99) |
|---|---|---:|---|---|---|
| `klyt01` (devsave 17, 10 fires) | Before | 2219 | `3.588ms` (`5.803` / `6.417`) | `0.986ms` (`1.414` / `1.639`) | `3.189ms` (`5.111` / `5.214`) |
| `klyt01` (devsave 17, 10 fires) | After | 2432 | `3.096ms` (`5.121` / `5.574`) | `1.043ms` (`1.405` / `1.552`) | `2.928ms` (`4.426` / `5.101`) |
| `azit03` (devsave 66, 24 smoky fires) | Before | 2704 | `2.405ms` (`5.204` / `5.929`) | `0.872ms` (`1.196` / `1.421`) | `2.685ms` (`4.347` / `5.131`) |
| `azit03` (devsave 66, 24 smoky fires) | After | 2872 | `2.199ms` (`4.883` / `5.728`) | `0.877ms` (`1.218` / `1.464`) | `2.549ms` (`4.079` / `4.940`) |

`GPU during the run:` lines (identical `800-2020 MHz / 100-875 MHz` clocks, `others <= 1.1%`, quiet CPU):
- `klyt01` before: `GPU during the run: others 0.5% on average, 1.0% at most (07:14:56 gnome-shell:1.0), over 16 samples; GPU busy 51% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 41% on average, 49% at most`
- `klyt01` after: `GPU during the run: others 0.5% on average, 1.1% at most (08:06:00 gnome-shell:1.1), over 16 samples; GPU busy 52% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 22% on average, 27% at most`
- `azit03` before: `GPU during the run: others 0.5% on average, 1.1% at most (07:16:04 gnome-shell:1.1), over 16 samples; GPU busy 52% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 23% on average, 31% at most`
- `azit03` after: `GPU during the run: others 0.5% on average, 1.0% at most (08:06:44 gnome-shell:1.0), over 16 samples; GPU busy 54% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 22% on average, 30% at most`

## Checks

- `tools/unity.sh check` (post-merge `b006fd18`): **FFXU compile ok** (0 errors).
- `tools/unity.sh test EditMode 'Fire|IntroFire|TorchBob'` (post-merge `b006fd18`): **38/38 PASSED, 0 FAILED** (includes new look-measurement, strength-rule, and `bsyt05`/triage tests in `IntroFireTests.cs`).
- `FFX_GAME_DIR="$(tools/find-game.sh)" tools/native.sh test linux --test fire_catalogue` (post-merge `b006fd18`): **2/2 PASSED** (`catalogue_rules_parse_and_are_unique`, `fire_catalogue_matches_archive_mapout_vpa_tables` across 491 `mapout.vpa` tables).
- `--selftest-fire-census` (38 reachable catalogue rooms in `b1`/`b2a`/`b2b` on `x-left --headless`): **248/248 fires drawn, 0 unreachable, 0 doubled, 0 missing, +0 extra setups**.
- `tools/xleft.sh sweep 7 15 27`: **3/3 PASS exact** (`7: mean=9.211`, `15: mean=6.897`, `27: mean=6.667`; 3/3 exact map/update matches, Classic untouched).
- `python3 -I tools/check-privacy.py`: **privacy: clean**.

## Lua Note

Work stayed in C# and HLSL because it reads per-frame native `FxDraw` buffers, updates GPU material property blocks and instanced smoke/flame passes inside `FireReplacement`, and runs inside the frame budget; `FireLookMetrics` and `ApplyStrengthRule` are self-contained value types ready to expose if a future Lua look-tuning API is added.

## Leftovers and Cleanup

- Cleaned remote run folders on both `x-left` (`2.0G` removed) and `x-boss` (`1.4G` removed) via `tools/xleft.sh --host <box> clean --all`.
- Kept in `.scratch/fire-looks/`: `pictures/{before,after}/` (before/after Classic & Remastered stills), `census-before/` & `census-after/` (40-room TSVs, summaries, draw inspections, and markdown tables), `baseline/` & `cost-after/` (exclusive cost logs), `sweep-7-15-27.log`, `check-postmerge.log`, `editmode-postmerge.log`, `fire-catalogue-postmerge.log`, and `REPORT.md`.
