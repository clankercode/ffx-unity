review portrait-outline: land with follow-ups
895030ae

Independent review of lane B87 `portrait-outline` (head `72eb2196`, merged with `ffxu-dev` through `9aa7cf91`, reviewed head `895030ae`).

## Findings and fixes

- **High — Render-target and material leak on battle end / title return** (`BattlePortraits.cs:193-199,246-255,301-316,734-737`). `Clear()` left `Texture`, `_canvas` (~21 MB at 1080p, ~60 MB at 4K), `_probe`, `_preCopy`, and `_commands` allocated after battle end or title return; `Release()` leaked `_outline` and did not clear `_request`. **Fixed (`1ac48911`)**: `Clear()` releases all RTs/material and clears pending requests; `_preCopy` releases when `KeepDiagnostics` turns off; added `Dispose()`, `EnsureTargets()`, and a 20-battle + resolution/UI-scale resize leak test.
- **High — Missing RT format and MSAA fallbacks** (`PortraitOutlineMask.cs:43-87`, `BattlePortraits.cs:501,522-536,651-664,796-830`). Hardcoded `R16G16B16A16_SFloat` + 4× MSAA without probing GPU format or MSAA support. **Fixed (`e8dc246c`)**: added `ResolveCanvasFormat` (`R16G16B16A16_SFloat → R16G16B16A16_UNorm → R8G8B8A8_UNorm`), `ResolveAtlasFormat`, `ResolveDepthFormat`, power-of-two `ResolveMsaa`, `Color32` async readback when `R8G8B8A8_UNorm` is chosen, actual `_canvas.antiAliasing` readback, and EditMode tests.
- **Medium — Unsorted `FFX_CHAR_GLASS` submeshes drawn before opaque** (`BattlePortraits.cs:856-912`). `ListOf()` emitted submeshes in hierarchy order without sorting by `material.renderQueue`, letting `FFX_CHAR_GLASS` (`queue 3100, ZWrite On`, e.g., Rikku `c041[1]`, `m069`/`m070`/`m073`) write depth ahead of opaque parts (`2000`). **Fixed (`778f8774`)**: zero-alloc stable `SortDrawsByQueue` + EditMode test.
- **Medium — Canvas cap >256 px, 4-tap blur at 2.03×–2.5×, shrink bleed, and 4K/130% double outlines** (`PortraitOutlineMask.cs:98-127`, `BattlePortraits.cs:605,627,659,721-775`, `PortraitOutline.shader:37-120`). `RenderSize()` inverted `Mathf.Clamp` when `big > 256` and `Probe`/`Outline` used `Mathf.Max(c.Size, c.CanvasSize)` (cell overflow); fixed `0.25/out` 4-tap offset blurred intermediate ratios (`2.03×` at 1080p-80%, `2.46×` at 720p-100%); slot shrink left stale `_big` pixels in the atlas; the `12+6` shader kernel split into a detached halo / double outline above `w = 2.5 px` (1080p-130%, 1440p, 2160p). **Fixed (`78ba31d0`)**: capped `RenderSize`, area-matched `BoxTapOffset`, gutter-safe `ClampPad`, `_shrunkMask` slot clear, concentric `1.1 px`-spaced inner solid rings for `w > 2.5 px`, and EditMode tests.
- **Diagnostic (`75d90969`)**: added `--portrait-ui-scale=F` (0.8–1.3) and `canvas_format=` logging in `PortraitSelfTest.cs` for UI-scale verification.

## Mask and visual audit

Scanned 140 cached `chr` models: 544/545 materials use `ClassicCharacter`/`ClassicCloth` (349 opaque, 178 alpha-cut, 17 `FFX_CHAR_GLASS`, 0 additive) and 1 (`m255[0]`) uses opaque `ClassicMap`. `HiddenParts` (`_AlphaThreshold=2`) and `ClothView` (`ClassicCloth` `_ClothBase`) clip cleanly in the canvas draw pass and write 0 coverage. Held weapons remain separate `Kind == 4` actors (pre-existing).

Live `x-left` captures after fixes (`895030ae`): crisp, gap-free outlines with zero blur or double outlines on Lulu (`150/150` left/right pins on GLCore `74 px` `msaa=4` `R16G16B16A16_SFloat`; `102 px` / `w=3.14` at 1080p-130%; `63 px` / `2.03×` at 1080p-80%; `25 px` / `5.12×` at 720p-80%), Yuna, Tidus, Rikku (`FFX_CHAR_GLASS`), Kimahri (horn), Wakka, Larva (glass), Gold Element, Water Flan (`FFX_CHAR_GLASS cut=0.00`), Dingo, Sinscale, Sin; plus the report's Bahamut aeon capture.

## Cost (`x-left --exclusive`, Vulkan, save 12 `--battle=9,0,0`)

AMD Radeon RX 5700 XT (RADV NAVI10), `1861×1024`, `tex 304×304`, `--portrait-cost=8` (7 avatars: Tidus, Yuna, Lulu, 3× Sinscale, Sin).

- **Before (`2748f74d`, pre-B87 colour-key):** `GPU during the run: others 0.5% on average, 0.9% at most (16:38:24 gnome-shell:0.9), over 32 samples; GPU busy 54% on average; shader clock 800-1655 MHz, memory clock 100-875 MHz; box CPU busy 26% on average, 34% at most`
- **After (`895030ae`, B87 + fixes):** `GPU during the run: others 0.5% on average, 1.0% at most (16:29:21 gnome-shell:1.0), over 32 samples; GPU busy 54% on average; shader clock 800-1655 MHz, memory clock 500-875 MHz; box CPU busy 27% on average, 38% at most`

| Phase / Delta | Main work (mean / p95 / p99) | Render thread (mean / p95 / p99) | GPU (mean / p95 / p99) | Own |
|---|---|---|---|---|
| Before `off` (n=4419) | 2.372 / 4.721 / 5.185 ms | 0.817 / 1.157 / 1.248 ms | 2.502 / 3.333 / 3.362 ms | 0.000 ms |
| Before `no-outline` (n=3407) | 2.942 / 5.307 / 5.889 ms | 1.295 / 1.716 / 1.896 ms | 3.187 / 3.463 / 3.487 ms | 0.453 ms |
| Before `on` (n=3320) | 2.954 / 5.385 / 6.106 ms | 1.357 / 1.774 / 1.965 ms | 3.256 / 3.506 / 3.529 ms | 0.470 ms |
| **Before `Δ on−off`** | **+0.582 / +0.664 / +0.921 ms** | **+0.540 / +0.616 / +0.717 ms** | **+0.754 / +0.174 / +0.167 ms** | — |
| Before `Δ on−no-outline` | +0.012 ms | +0.062 / +0.057 / +0.069 ms | +0.070 / +0.044 / +0.042 ms | — |
| After `off` (n=4470) | 2.369 / 4.751 / 5.231 ms | 0.804 / 1.151 / 1.230 ms | 2.463 / 3.236 / 3.269 ms | 0.000 ms |
| After `no-outline` (n=3406) | 2.916 / 5.291 / 5.898 ms | 1.299 / 1.720 / 1.892 ms | 3.173 / 3.428 / 3.451 ms | 0.464 ms |
| After `on` (n=3405) | 2.894 / 5.301 / 5.873 ms | 1.297 / 1.737 / 1.923 ms | 3.176 / 3.446 / 3.473 ms | 0.462 ms |
| **After `Δ on−off`** | **+0.525 / +0.550 / +0.642 ms** | **+0.493 / +0.586 / +0.693 ms** | **+0.713 / +0.210 / +0.204 ms** | — |
| After `Δ on−no-outline` | −0.022 ms | −0.002 / +0.016 / +0.031 ms | +0.003 / +0.018 / +0.023 ms | — |

**Main-thread `+0.58 ms` analysis:** None of it is new in B87. Pre-B87 measured `+0.582 ms` (`own 0.470 ms`); after B87 + fixes it is `+0.525 ms` (`own 0.462 ms`, `0 B/f` steady-state by code inspection — Mono's `GC.GetAllocatedBytesForCurrentThread()` reads 0), faster on all three threads (`−0.057 ms` main, `−0.047 ms` render, `−0.041 ms` GPU; outline-only GPU overhead fell from `+0.070 ms` to `+0.003 ms` by dropping the full-atlas `_copy` blit). The pre-existing `0.46 ms` comes from 80 `DrawRenderer` calls plus 4 fiends running 192-vertex `PortraitBody.Pose` + `PortraitFraming.Fit` every rendered frame (~215 FPS uncapped).

## Checks (at `895030ae`)

- `tools/unity.sh check`: `FFXU compile ok` (0 errors).
- `tools/unity.sh test EditMode "PortraitOutlineTests|PortraitFramingTests|BattleUiTests"`: `100 passed, 0 failed, 0 skipped` (10 `PortraitOutlineTests` pass).
- `tools/unity.sh build linux64`: `FFXU build linux64: Succeeded (0 errors)`.
- Privacy check: `python3 -I tools/check-privacy.py` passed on every commit; `upstream/` untouched; no `Settings/*.asset` or `ProjectSettings/*.asset` diffs.
- Run folders cleaned on `x-left` and `x-boss` (`tools/xleft.sh clean`).

## Follow-ups (out of lane scope / pre-existing)

1. **Portrait redraw/pose caching (pre-existing B28/B37, `BattlePortraits.cs:565-637`):** Skip cell redraw when paused or pose/size/backdrop is unchanged, compute fiend `PortraitBody.Pose` + `PortraitFraming.Fit` once per 30 Hz game update instead of every rendered frame (~7× fewer fits at 215 FPS), and optionally cap portrait redraws to 60 Hz.
2. **Separate alpha blend for overlapping glass (`Runtime/Shaders/Resources/ClassicCharacter.shader:54`, shared shader):** `Blend [_SrcBlend] [_DstBlend]` writes `a_s² + a_d(1 − a_s)` to alpha; using `Blend [_SrcBlend] [_DstBlend], One [_DstBlend]` would make Porter-Duff OVER alpha exact where two `FFX_CHAR_GLASS` layers overlap.
3. **`Ui.OnDestroy` HUD disposal (`Runtime/UI/Ui.cs:222,852`, shared file):** Forward `Ui.OnDestroy()` to `BattleHudView.Dispose()` → `BattlePortraits.Dispose()` in addition to `Application.quitting` and `Clear()`.
