ready ffbbe4dc

# Lane B115 `see-through-circle`

Branch `lane/see-through-circle` at `ffbbe4dc` (`1971b43e`, `ac9f49a1`, merged `ffxu-dev` `ba1dc931`).

## Rule & numbers
- **Pixel-round circle (`ThirdPersonView.cs`, `SeeThroughFade.cs`, `SeeThrough.hlsl`):** replaced `right/tanX` with `right/tanY` alongside `up/tanY`, so `length(screen - centre)` measures pixels / `(H/2)` identically at 16:9, 21:9, 4:3 and portrait. Kept shader arithmetic, 4×4 Bayer screen-door, `SeeKeep = 0.25`, `SeeEdge = 0.30`, `0.45h` depth margin, floor guard, character/cloth exclusion, and radius `0` outside Third person.
- **Leader-height sizing & clamps:** world diameter at leader depth `zc` is **4 / 6 / 9 leader heights** (`Small / Normal / Large`, default `Normal`), `r = (D/2 * h) / (zc * tanY)`, clamped to `[0.08 * min(1, aspect), min(sqrt(4 * maxShare * aspect / pi), min(1, aspect))]` with upper screen-area caps **6% / 11% / 20%** (`Large` capped at B104's `Small`). At zoom `1×` (`5.3h` boom, `50°` FOV), viewport height is `4.94h` (unclamped `6h` would be `121%` of height / `59%` of 16:9); per-size caps keep `Small < Normal < Large` distinct at `1×` (`37% / 50% / 67%` of height) and yield exact `4h / 6h / 9h` diameters past `2.2–2.7×` (at `3×`: `27% / 41% / 61%` height, `3.2% / 7.2% / 16.3%` area).
- **Settings:** renamed `SeeThroughSize` to `Small / Normal / Large` (ordinals `0/1/2` preserved) and labels `"Small" / "Normal" / "Large"`. Added `ThirdPersonView.ParseSeeThroughSize` mapping `"Half the view"`/`"Half"` → `Normal`, `"Small"` → `Small`, `"Large"` → `Large` (also `--see-through-size=`). Remains a session static on `CameraModes`; documented in `docs/dev-tools.md`. Stayed in C#/HLSL because clipping and `beginCameraRendering` globals live in the render loop.

## Checks & test totals
- `tools/unity.sh check` (`ac9f49a1`, `883f19e1`): `FFXU compile ok`.
- `tools/unity.sh test EditMode ThirdPersonViewTests` (`ffbbe4dc`): **20/20 passed, 0 failed, 0 skipped**.
- `tools/unity.sh build linux64` (`ac9f49a1`): `Succeeded (0 errors)`.
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- Cleaned both boxes: `x-left` (`clean --all`, 408M), `x-boss` (`clean --all`, 305M).

## Pictures (`.scratch/see-through-circle/`, Remastered, `x-left` windowed)
Side-by-side grids vs build 067 `Half` in `compare/`:
- `kilika-z1-compare.png`, `kilika-z3-compare.png` (map 46, yaw 178, zoom `1×`/`3×`).
- `besaid-z1-compare.png`, `besaid-z3-compare.png` (map 17, yaw 26, zoom `1×`/`3×`).
- `kilika-21x9-compare.png` (map 46, zoom `3×`, 21:9 `1680×720`: stretched oval vs round circle).

## Left in `.scratch/` & notes
Kept `PROMPT.md`, `REPORT.md`, `before/` (5 PNGs, 18M), `after/` (15 PNGs, 52M), `compare/` (5 PNGs, 52M) in `.scratch/see-through-circle/`; removed `.scratch/xleft`, `.build/player` and logs. Wrote main tree `.scratch/build-waits/see-through-circle.md`. Known: Besaid map 17 entrance 0 has no walls within zoom-`1×` reach (`87` units), so `besaid-z1` verifies floor preservation while `besaid-z3` and Kilika show fading.
