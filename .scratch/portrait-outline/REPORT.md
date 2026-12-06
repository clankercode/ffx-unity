ready 72eb2196

# Lane B87 `portrait-outline` report

## Cause
150 idle frames of Lulu on dev save 12 (`--battle=9,0,0` Sin's Fin; save 69 unused). Baseline (1× 4×MSAA colour-key) had **0/150** colour-key misses on rasterized pixels (`|c-back|_1 >= 0.012 > 0.00868`). Flicker came from **sub-pixel rasterization + coarse mip drop-off under `_AlphaThreshold=0.82`** (14/24 Lulu draws):
- `45px` (1080p small): all 4 pins **0/150**.
- `76px` (1080p large): L-red 150/150, L-blue **52/150** (Classic 44/150, GLCore 28/150), R pins **0/150**.
- `52px`/`31px` (720p): L-red 125/150 & 1/150; L-blue 5/150 & 0/150.
Supersampling dilutes sub-pixel `|c-back|`, so a real coverage mask is also needed.

## Fix & options measured
Tested depth (`Texture2DMS`+R8), alpha coverage, stencil, 1× (4×/8× MSAA), and 2× (1×/2×/4× MSAA; party vs all) on Vulkan/GLCore:
- `1× 8×MSAA` still dropped L-blue (`51/150`) and R-blue (`0/150`) from 1× mips (`-0.008ms` p95 GPU).
- `2×` (1×/2×/4× MSAA) all held 4/4 pins `150/150` at `76px`; **4× MSAA** stopped tassel/edge shimmer (`+0.013..+0.043ms` p95 GPU).
- **Alpha coverage** (`R16G16B16A16_SFloat`, cleared `a=0`) beat depth (3 passes, 3 RTs, SM 4.5, softer mask) and stencil (no direct ring sample): 2 passes, 1 canvas RT, SM 3.5, hardware MSAA + bilinear resolve, protects `FFX_CHAR_GLASS` (`InsideDivisor=0.7`), removes colour key (also in fiend contrast `Read()`).
- Party renders at `max(2×big,128)` px (cap 256; 4-tap box when `>2×`); fiends at `2×` slot (`PortraitOutlineMask.cs`, `PortraitOutline.shader`, `BattlePortraits.cs`). After: **150/150** all 4 pins + shaft at `76px` (both looks) and `45px`; `31px` 720p small **150/150** outlined.

## Cost (`x-left --exclusive`, 1920×1080, RX 5700 XT, save 12 `9,0,0`, 7 avatars; ms `mean/p95/p99`, work)
- **Vulkan before** (`others 0.0%/0.5%`, `800-1725/500-875 MHz`, `CPU 37%/50%`): `on-off` main `+0.540/+0.452/+0.585`, render `+0.516/+0.606/+0.656`, GPU `+0.648/+0.167/+0.158` (`on-no-outline` render `+0.096`, GPU `+0.076`; own `0.467ms, 0B`).
- **Vulkan after** (`others 0.0%/0.5%`, `800-1505/500-875 MHz`, `CPU 25%/32%`): `on-off` main `+0.579/+0.612/+0.634`, render `+0.498/+0.562/+0.597`, GPU `+0.667/+0.212/+0.204` (`on-no-outline` render `+0.014`, GPU `+0.020`; own `0.453ms, 0B`).
- **GLCore after** (`others 1.4%/1.8%`, `800-1805/100-875 MHz`, `CPU 28%/35%`, no GPU timer): `on-off` main `+0.942/+0.916/+0.904`, render `+0.407/+0.224/+0.324` (`on-no-outline` render `+0.013`; own `0.563ms, 0B`).

## Pictures (`.scratch/portrait-outline/`)
`lulu-before-after-remastered-76px.png`, `lulu-before-after-remastered-45px.png`, `lulu-before-after-classic-76px.png`, `lulu-after-150frames-76px.png`, `lulu-after-150frames-45px.png`, `battle-screen-after-remastered.png`, `party-fiends-aeon-after.png` (Tidus/Yuna/Wakka/Lulu/Valefor/Klikk/Sinscale/Sin's Fin/Larva/Gold Element; both looks).

## Checks & cleanup
- `tools/unity.sh check`: ok; `tools/unity.sh test EditMode "PortraitOutlineTests|PortraitFramingTests|BattleUiTests"`: **80 passed, 0 failed, 0 skipped** (6 new). No sweep/full suite (portrait UI only).
- `python3 -I tools/check-privacy.py`: clean. Cleaned `x-left`/`x-boss` (`clean --all`), `.build/player`, temp logs; `.scratch/portrait-outline/` keeps `PROMPT.md`, `REPORT.md`, and 7 PNGs.
