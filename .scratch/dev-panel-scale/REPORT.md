ready df602595

# Lane B101 `dev-panel-scale` report

## Scale rule & changes

- **`Runtime/Debug/DevPanelScale.cs`** (new): `PanelScaleMode.ConstantPixelSize` with `BaseScale(w, h) = 1.0` up to 1080p height and `clamp(sqrt(h / 1080), 1.0, 2.0)` above (1920×1080 → `1.000`, 2580×1343 → `1.115`, 2560×1440 → `1.155`, 3840×2160 → `1.414`), multiplied by Settings › Developer › **Developer panel size** (`75%` / `100%` / `125%` / `150%`, default `100%`; persisted in `UserSettings.DeveloperPanelScale`, `--dev-panel-scale=` override).
- **`Runtime/Debug/StateOverlay.cs`** (F12 / Shift+F12) & **`Runtime/FpsOverlay.cs`** (F9): both grew identically in B11 (`84b2369f`) when moved from `ConstantPixelSize` to `1280×720 ScaleWithScreenSize`. Both now apply `DevPanelScale` while staying inside `UI.SafeArea`. Native `PanelSettings.scale` keeps SDF text sharp and click targets accurate.
- **`Runtime/Debug/FpsHud.cs`** (`-` compact sparkline): compared against 060 (`daa1e752`); it already used `1280×720 ScaleWithScreenSize` in 060 and aligns `BoosterView` via `FpsHud.BottomRef`, so it was left unchanged.
- **`Runtime/UI/OptionsPanel.cs`**, **`Runtime/SelfTests/AspectShotsTest.cs`**, **`Tests/EditMode/DevPanelScaleTests.cs`**, **`docs/dev-tools.md`**: registered the Developer page row, added `devpanel`/`devpanel-compact` aspect scenes (with live virtual-mouse clicks on F12 buttons), added EditMode tests, and updated docs.
- **Lua:** stayed in C# because `PanelSettings` scaling is an engine UI Toolkit concern on C# developer overlays.

## Checks

- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "DevPanelScaleTests|DeveloperPageTests|DevToolsTests|FpsHudTests|PcSettingsTests|ViewportTests"`: **79 passed, 0 failed, 0 skipped** (`DevPanelScaleTests` 5, `DeveloperPageTests` 15, `DevToolsTests` 4, `FpsHudTests` 28, `PcSettingsTests` 13, `ViewportTests` 14).
- `tools/unity.sh build linux64`: `Succeeded (0 errors)`.
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- Live player checks (`x-boss` hidden Vulkan, `--devsave=7 --assume-focus`):
  - `--selftest-aspects --aspect-scene=devpanel --aspect-sizes=1920x1080,2580x1343,3840x2160`: **PASS** (`0 errors`); F12 card width `530 px` (`1.000×`), `591 px` (`1.115×`, vs `989 px` in 062 / `530 px` in 060), `750 px` (`1.414×`, vs `1590 px` in 062); safe-area `inside=True` and virtual-mouse clicks on `Snapshot`/`Actors` passed at all 3 sizes.
  - `--selftest-aspects --aspect-scene=overlays --aspect-sizes=1920x1080,2580x1343,3840x2160`: **PASS** (`0 errors`); Shift+F12 (`666` / `759` / `952 px`) and F9 both compact and sharp.

## Pictures & cleanup

- `.scratch/dev-panel-scale/` keeps `PROMPT.md`, `REPORT.md`, and 14 cited PNGs: `060-{f12,shift-f12}-2580x1343.png`, `062-{f12,shift-f12}-{1920x1080,2580x1343,3840x2160}.png`, and `after-{f12,shift-f12}-{1920x1080,2580x1343,3840x2160}.png`.
- Cleaned `x-boss` and `x-left` (`clean --all`), deleted local `.build/player` and temp logs. Known issues: none.
