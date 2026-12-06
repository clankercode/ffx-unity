review viewport: land with follow-ups
760e2f09

Independent review of lane B11 `viewport` (initial head `c9cc4504`; merged `ffxu-dev` through `8484710e`, including B70 `click-to-move`, B75 `look-switch`, `shadow-harness` and `ops-help`). All four bugs found during review are fixed on `lane/viewport` and verified.

## Fixes committed

1. `84b2369f` — **Overlays, saves, name entry and Skip FMV in `SafeArea`; panel scaling synced.**
   - `FpsOverlay.cs` (F9), `StateOverlay.cs` (F12 / Shift+F12), `FpsHud.cs` (FPS HUD), `Ui.cs` (`_saveNoticeBox`), `AnywhereLoadView.cs`, `NameEntryView.cs` and `SkipFmvButton.cs` were outside `SafeArea`, drifting to the far edges at 32:9, and F9/F12 kept `ConstantPixelSize` (tiny at 4K).
   - Fixed `SafeArea.Create` to place immediately when `root.layout` is already non-zero (for lazily-built panels), added `SafeArea.Attach` (keeping `_saveNoticeBox` above `_saves` in draw order) and `SafeArea.SyncReference`, and moved all seven screens into `SafeArea` with `ScaleWithScreenSize`.
2. `4849d63f` — **2D room Vert- top/bottom fill, cutscene-cap 2D guard, and MovieView RT restore.**
   - The implementer pictured devsave 62 (Bikanel Oasis, a 3D map) rather than a 2D room. Testing a real 2D room (`devsave 52`, `kami01`) showed bare black bars above and below the painting at 1:2 and 9:16 in Classic look (`RoomSideFill` only filled left/right strips).
   - Extended `MapLayers` + `RoomSideFill` + `RoomSideFill.shader` to also fill top/bottom edge rows under Vert- (4:3..32:9 unchanged), guarded `CutsceneCap` on unsqueezed 2D rooms via `!_layers.HasLayers` in `StateView3D.cs`, and restored `RenderTexture.active` after `MovieView`'s 48×27 fill blit.
3. `a35b3e46` — **`SafeArea.Fit` clamp tests and non-tautological `ScreenPointToRay` tests.**
   - `ViewportTests.cs` had zero tests for `SafeArea.Fit`, and `ScreenPointToRayMatchesTheProjectionUnderVertMinus` called `cam.ScreenPointToRay(cam.WorldToScreenPoint(world))` without a `RenderTexture` (a headless tautology).
   - Added `SafeAreaFitClampsLandscapePortraitAndSquare`, `TwoDRoomVerticalFillBoundsFollowVertMinus`, and `ScreenPointToRayMatchesIndependentProjectionAtEveryAspect` (attaching a `RenderTexture` per size and projecting independently with `proj * cam.worldToCameraMatrix` across 4:3, 16:9, 21:9, 32:9, 9:16 and 1:2, with rotated/translated camera, non-zero shift and squeezed 2D frustums). Added `settings`, `fieldmenu` and `overlays` scenes to `AspectShotsTest.cs`.
4. `760e2f09` — **`FieldMenuBackdrop` behind `Ui.SafeArea` (draw-order bug caught by 16:9 diff).**
   - `Ui.Awake` added `FieldMenuBackdrop` to `root` after `Ui.SafeArea`, so moving `FieldMenuView`'s panels into `Ui.SafeArea` placed them behind the field-menu dimmer (dimming Menu and Party cards by ~10/255 at every aspect). Creating `FieldMenuBackdrop` before `Ui.SafeArea` restored exact 16:9 parity (`Menu` diff `10.43 -> 0.0000`, `Party` diff `10.47 -> 0.0076`).

## 16:9 proof (against `ffxu-dev` `8484710e`)

- **Sweep (`tools/xleft.sh sweep 7 15 27`, at `760e2f09`):** `3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: 6.908 / 9.165` (`7: 9.165`, `15: 6.908`, `27: 6.669`).
- **UI pixel comparison (`ffxu-dev` `8484710e` vs `lane/viewport` `760e2f09`):**
  - Welcome (`1920×1044`): full mean diff `0.004`, card box `0.0002` (`max 1/255`).
  - Esc menu (`1280×720`): full `0.0169`, card box `0.0000` (`max 1/255`).
  - Esc Saves (`1280×720`): full `0.0048`, panel box `0.0007` (`max 1/255`).
  - Battle HUD (`1280×720`): full `0.0802`, commands box `0.0031` (`max 1/255`), gauges box `0.0133` (`max 5/255`).
  - Field menu (`1280×720`, after `760e2f09`): full `0.5801` (blurred background timing), Menu box `0.0000` (`max 0/255`), Party box `0.0076` (`max 2/255`).

## Aspect policy, 2D rooms and B70 click-to-move

- Projection maths verified by EditMode tests and pictures: fixed vertical FoV on 4:3..16:9, Hor+ above 16:9, Vert- keeping the 4:3 box below 4:3 (`ScaleY = (4/3)/aspect`).
- **2D room (`devsave 52`, `kami01`, Classic look):** 3D characters align with the painting at 16:9, 32:9, 9:16 and 1:2; B51 side fill works at 32:9; Fix 2 (`4849d63f`) fills top/bottom strips at 1:2 and 9:16 (mean luma `52.2 -> 70.4`, no bare black bars). Note: under Remastered look on `kami01`, R8's `UnderwaterLook` overwrites far-plane pixels (pre-existing R8/B51 interaction, outside B11).
- **Cutscene cap & movie wash:** `CutsceneCap` dims/blurs strips past the setting (`16:9` default / `21:9` / `Full` in Settings › Display), off at 16:9, in 2D rooms, and under movies. `MovieView` renders a 48×27 soft wash behind pillarbox/letterbox bars.
- **B70 click-to-move live proof (`--selftest-click-move --devsave=7 --assume-focus`, x-boss):**
  - **21:9 (`1920×822`):** `PASS: all stages passed in /map/bsil/bsil00/ (scene3d=True, detour=True, talkWorker=18)`.
  - **1:2 (`540×1080`):** `PASS: all stages passed in /map/bsil/bsil00/ (scene3d=True, detour=True, talkWorker=18)`.

## Resize finding

- **What `49/100` edge strip actually is:** `ResizeSelfTest.Jumps` cycles 6 sizes; out of 100 transitions, **49** grow the window width (`1024->1440`, `900->1600`, `1152->1280`). On composited X11/XWayland (`CompositeRedirectManual`), growing a window allocates a new backing pixmap, copies the old contents to top-left (`NorthWestGravity`), and zero-fills the newly grown strip until Unity presents the resized frame (~1 frame later). It is a real visible ~1-frame black strip on the growing edge—not a stretched frame and not a full-window flash. Only `_NET_WM_SYNC_REQUEST` (unimplemented by Unity's X11 window) can eliminate it on X11/XWayland. Native Wayland (`-force-vulkan -force-wayland`) synchronizes resizes via `xdg_surface.configure` / `ack_configure` and `ResizeGuard` cleanly logs no X11 window.
- **Live 100-resize test on x-left (`--api glcore`, GNOME Mutter XWayland, `--selftest-resize --devsave=7`):**
  - Guard **on** (`bit gravity 0 -> 1`, `background None`): **0/100** full-window black (`0/3746` X samples, `0/711` Unity frames), edge strip in `49/100` (`1202` samples) — **PASS**.
  - Guard **off** (`bit gravity 0`): **0/100** full-window black on Mutter/GLCore (`0/4852` X samples, `0/711` Unity frames), edge strip in `49/100` (`1458` samples) — whereas on KWin/Vulkan XWayland (x-boss, report data), guard off had `86/100` (jumps) and `97/100` (drag) full-window black, reduced to **0/100** by `ResizeGuard`.

## Screens that still break or need layout follow-up at 32:9 or 9:16

- **32:9:** None found. Besaid, battle HUD, Esc, Settings, field menu, welcome, F9, Shift+F12 and save toast all stay inside the centred 21:9 safe area.
- **9:16:**
  - **Esc / PC menu (`pc-shell-compact` / `pc-shell`):** Readable and nothing cut off (all Settings › Display rows fit cleanly), but the card spans `60%–76%` of the 1705-unit portrait height, leaving large empty vertical space below the rows (B7's landscape percentage margins).
  - **F9 + Shift+F12 open together:** `StateOverlay` compact mode has no `maxWidth` cap, so its long `Host memory:` line (~680 units) overlaps the 420-unit F9 card on a 960-unit portrait panel (`overlays-608x1080.png`). Alone, each fits cleanly.

## Cost (x-left `--exclusive`, AMD Radeon RX 5700 XT, Vulkan, Besaid devsave 7, `--bench=field --bench-seconds=10`, remastered)

| Build | Size | Main work mean / p95 (ms) | Render mean / p95 (ms) | GPU mean / p95 (ms) | Between frames (fps / p99) | GPU others / clocks / box CPU |
|---|---|---:|---:|---:|---:|---|
| Before (`ffxu-dev` `8484710e`) | 1600×900 (16:9) | 3.83 / 8.17 | 0.84 / 1.14 | 2.67 / 3.14 | 241.5 / 9.03 ms | others 0.6% avg (0.8% max), 800–1435 MHz / 100–875 MHz, CPU 22% (26% max) |
| After (`lane/viewport` `f00d7c03`) | 1600×900 (16:9) | 3.88 / 8.18 | 0.83 / 1.12 | 2.68 / 3.13 | 239.4 / 9.05 ms | others 0.6% avg (0.9% max), 800–1310 MHz / 100–875 MHz, CPU 22% (26% max) |
| Before (`ffxu-dev` `8484710e`) | 1920×540 (32:9) | 3.90 / 8.30 | 0.85 / 1.16 | 2.58 / 2.64 | 237.6 / 9.05 ms | others 0.5% avg (0.8% max), 800–800 MHz / 500–875 MHz, CPU 21% (25% max) |
| After (`lane/viewport` `f00d7c03`) | 1920×540 (32:9) | 3.88 / 8.17 | 0.86 / 1.17 | 2.57 / 2.64 | 238.2 / 9.23 ms | others 0.5% avg (0.8% max), 800–800 MHz / 100–875 MHz, CPU 22% (26% max) |

Zero measurable per-frame cost (all deltas within ±0.05 ms run-to-run noise; `760e2f09` only reorders two `VisualElement` registrations once in `Ui.Awake`).

## Checks run

- `tools/unity.sh check` (at `760e2f09`): `FFXU compile ok`.
- `tools/unity.sh test` (at `760e2f09`, `.scratch/unity-EditMode.JSn4Lbu7.xml`): `1334 total, 1327 passed, 0 failed, 7 skipped` (14/14 in `ViewportTests`).
- `tools/unity.sh build linux64` (at `760e2f09`): `FFXU build linux64: Succeeded (0 errors)`.
- `tools/xleft.sh sweep 7 15 27` (at `760e2f09`): `3/3 PASS`, 3/3 exact map/update matches, median / worst `6.908 / 9.165`.
- Live resize on x-left (`--api glcore`, 100 jumps): `0` black frames (X and Unity), `49` grown-edge strips.
- B70 click-to-move live self-test: `PASS` at 21:9 (`1920×822`) and 1:2 (`540×1080`).
- Privacy check (`python3 -I tools/check-privacy.py`): `privacy: clean`.
- Remote run folders cleaned (`tools/xleft.sh clean` on x-left and x-boss).
- Review pictures kept in `.scratch/b11/review/` (`field/`, `battle/`, `esc/`, `settings/`, `fieldmenu/`, `overlays/`, `room2d-52-fixed/`, `welcome-{1440x1080,1920x1080,1920x822,1920x540,608x1080}/`, plus `ffxu-dev-720/` and `viewport-720/` for the 16:9 pixel diffs).

## Follow-ups

1. **Field-of-view preference (`Classic` / `Wide`):** requested in `docs/lanes/briefs/B11-viewport.md`, not implemented by the lane (only `Cutscene width` exists in Settings › Display).
2. **Portrait layouts at 9:16:** compact portrait height/layout for the Esc card (`pc-shell-compact`) and a `maxWidth` / wrap on compact `Shift+F12` so it doesn't overlap F9 when both are open on a 960-unit portrait panel.
3. **2D room `RoomSideFill` under Remastered look (R8/B51):** on `kami01`, `UnderwaterLook` overwrites far-plane pixels where `RoomSideFill` draws with `ZWrite Off`.
