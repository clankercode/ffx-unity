ready 931e41b2

# B142 water-3: Remastered sea & waterfall effects (Q-35)

## What was wrong & root causes

1. **Washed-out milky grey open sea & blurry cloud smears (`bsil05` Q-35, `bsil00`, `lchb05`):**
   - `Water.hlsl` evaluated Schlick Fresnel on `flatN` up to `1.0`, hitting `R = 0.70-0.95` at grazing angles from cliffs/beaches, and double-attenuated `P` by `(1-R)^2` toward near-black `body` (`bsil05` `MaterialColour ≈ (0.002, 0.024, 0.056)`, `bsil00` `(0,0,0)`), wiping out the ocean's blue wave texture under flat white cloud reflections.
   - `ripple` used world `(n.xz - flatN.xz) * 0.06` (camera-yaw dependent and isotropic), leaving large clouds barely rippled.
2. **Horizon & fog seams:**
   - Reflections bypassed `FFX_FOG`, letting un-fogged clouds punch through 100% fog to `lchb05`'s zig-zag mesh edge.
   - In `bsil00`, the level lagoon sheet held `R ≈ 0.75` right to its outer edge where the non-level open-sea cylinder had `R = 0`, creating a hard dark-green wall across the sea.
   - On `mode == 1` alpha-blended seas (`bsil05` over its turquoise shoal), `edgeAlpha = smoothstep(0, 0.18, c.a)` jumped alpha to ~0.85 where `c.a` feathered.
3. **Blinding white waterfall clouds (`bsil05` Q-35):**
   - `FallingWaterShapes.End` only iterated `_staging`, never pushing empty frames into `Loop` on silent updates (inflating flipbook duty cycle).
   - `FallingWaterRuntime.ScrollOf` scrolled atlas UVs at 200 u/s on flipbook `Part.Strip` quads; `FfxuFallingWater.shader` also added white landing `foam` to mid-cliff `Strip`s and stacked dense `Mist`/`Foam` discs.

## General fix (`642821b2`, merged `ffxu-dev` at `931e41b2`)

- **Water (`WaterRules.cs`, `Water.hlsl`, `WaterRuntime.cs`, `WaterSelfTest.cs`, `Water/README.md`):** wave-normal rough Fresnel (`RoughFresnel`), room-fog attenuation (`FogFactor`), view-space anisotropic wave ripples, near-preserving distance fade (`DistanceFade`), geometric outer sheet-edge feathering wherever non-level water extends beyond a level plane (`FeatheredBounds`/`SheetEdgeFade`), preserved wave body under `R`, linear `mode == 1` coastal alpha feather, and `--water-sea=balanced|deep|bright` (`balanced` default). Classic untouched.
- **FallingWater (`FallingWaterShapes.cs`, `FallingWaterRuntime.cs`, `FfxuFallingWater.shader`):** record silent flipbook updates as empty frames, disable UV scroll on `Part.Strip`, restrict landing foam/shimmer to `Part.Sheet`, support all `ClassicEffect` colour forms, soften wispy mist/foam puffs.
- **Lua:** no new Lua API (shader/render rules; settings rows unchanged, same as R11).

## Choice gallery & evidence

- **Gallery:** `http://x-boss:10435/ffxu/water-3/index.html` (listed on `galleries.html`; server port 35227; original `water/` gallery untouched).
- **Pictures (`.scratch/water-3/pics/`):** `q35-wide-{look-classic,before,classic,balanced,deep,bright}.jpg`, `q35-sea-{classic,before,balanced,deep,bright}.jpg`, `bsil00-sea-{classic,before,balanced,deep,bright}.jpg`, `ptkl01-{before,balanced}.jpg`, `lchb05-{before,balanced}.jpg`.

## Cost (x-left `--exclusive`, 1861x1024 Vulkan, uncapped, 4 s/option)

- GPU during runs: Q-35 before others 0.4% avg / 1.1% max, CPU 23% avg; Q-35 after others 0.5% / 1.0%, CPU 24%; `bsil00` before others 0.4% / 1.1%, CPU 24%; `bsil00` after others 0.4% / 1.0%, CPU 24%; clocks 800-2020 / 100-875 MHz on all four.

| Room & option | Main work mean / p95 / p99 (ms) | Render mean / p99 | GPU mean / p95 / p99 (ms) | Planar − Classic (main / GPU) |
| --- | --- | --- | --- | --- |
| Q-35 Before Classic (avg 1st/last) | 1.516 / 4.154 / 4.613 | 0.751 / 1.105 | 2.054 / 2.843 / 3.673 | — |
| Q-35 Before Planar High | 2.160 / 4.869 / 5.232 | 0.976 / 1.415 | 2.458 / 3.894 / 3.963 | +0.644 / +0.404 |
| Q-35 After Classic (avg 1st/last) | 1.557 / 4.302 / 4.822 | 0.777 / 1.155 | 2.128 / 3.297 / 3.792 | — |
| Q-35 After Planar High | 2.220 / 4.874 / 5.452 | 1.020 / 1.488 | 2.507 / 3.932 / 3.961 | +0.663 / +0.379 |
| `bsil00` Before Classic (avg) | 1.626 / 3.367 / 3.775 | 0.723 / 1.064 | 2.098 / 2.628 / 3.225 | — |
| `bsil00` Before Planar High | 2.307 / 4.155 / 4.543 | 0.974 / 1.359 | 2.631 / 4.157 / 4.664 | +0.681 / +0.533 |
| `bsil00` After Classic (avg) | 1.666 / 3.410 / 3.917 | 0.720 / 1.085 | 2.120 / 2.750 / 3.536 | — |
| `bsil00` After Planar High | 2.351 / 4.194 / 4.559 | 0.960 / 1.339 | 2.645 / 4.119 / 4.752 | +0.685 / +0.525 |

## Tests & cleanup

- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "WaterRules|FallingWater"`: 55/55 passed, 0 failed.
- Live checks: `--selftest-water` PASS on Q-35 (`bsil05`), `bsil00`, `ptkl01`, `lchb05` (Classic after mirror 0.00% diff); `--selftest-falling-water` PASS on Q-35 (`switch, held, x1/x2/x4`).
- `tools/xleft.sh sweep 7 15 27`: 3/3 PASS, 3 exact map/update matches, mean RGB 9.288 / 6.898 / 6.669.
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- Cleaned `/data/shared/ffxu-runs/water-3` (including all copies of the owner's save) on both `x-left` and `x-boss`. Left in `.scratch/water-3/`: `PROMPT.md`, `REPORT.md`, `cost-*.txt`, `pics/` (22 cited JPEGs).
