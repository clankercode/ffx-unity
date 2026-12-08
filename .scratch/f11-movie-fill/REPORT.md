ready 27776f2d

# B155 f11-movie-fill

## What changed

1. **F11 toggles fullscreen** (`FfxuKeys.cs`, `DisplayChoice.cs`, `OptionsPanel.cs`):
   - Added fixed action `FfxuAction.Fullscreen` (`"fullscreen"`, label `"Fullscreen"`, key `F11`, withheld, not rebindable) so Settings › Controls lists `Fullscreen   F11` greyed like F7.
   - Added `FullscreenToggle` state machine and `OptionsPanel.ToggleFullscreen()` polled in `WindowSizeKeeper.Update()` whenever focused and not capturing a key bind, working in every state (field, battle, menus, Esc menu, movies, title).
   - Windowed → borderless fullscreen (`FullScreenMode.FullScreenWindow`, `WindowMode = 0`) at monitor native size while recording the last windowed size and position (`Screen.mainWindowPosition` / `Screen.mainWindowDisplayInfo`). Fullscreen → windowed (`WindowMode = 1`) restoring the last windowed size (fallback: saved size, then 1280×720 clamped to monitor) and position once settled.
   - Persists `WindowMode` via `UserSettings.Save` + `WriteSavedScreenPrefs` (unless `-screen-fullscreen`/`--window-mode=` pinned the mode for the run, in which case F11 still toggles live without clobbering `settings.json`) and refreshes Settings › Display live.
   - Kept in C#/HLSL rather than Lua because `Screen.SetResolution` / `MoveMainWindowTo` and per-frame multi-pass GPU shaders need engine/render access.

2. **Smooth movie side fill** (`MovieSideFill.cs`, `FfxuMovieFill.shader`, `MovieView.cs`):
   - Replaced the single 48×27 bilinear blit with a 6-pass single-`CommandBuffer` pipeline: progressive ½ → ¼ → ⅛ 5-tap Dual-Kawase downsample into `R16G16B16A16_SFloat` linear targets (720p: 640×360 → 320×180 → 160×90; 1080p/4K capped: 960×540 → 480×270 → 240×135), 13-tap separable Gaussian blur (7 bilinear taps/axis, scaled with height), and 4-tap cubic B-spline upsample to ¼ source (320×180 / 480×270) with 0.30 ambient darkening and ±0.5 LSB fixed Interleaved Gradient Noise dither.
   - Updates once per shown movie frame (including FSR 3 midpoint frames so 60 fps motion stays locked to the main picture). Used in both Classic and Remastered; 16:9 and `--movie-fill=off` allocate zero fill RTs and show plain black bars.

## Pictures (x-left, Vulkan, 2560×1080, Luca FMV `devsave=22`)

- Before (48×27): `.scratch/f11-movie-fill/before-2560x1080.png`, 3× crops `before-leftbar-3x.png`, `before-rightbar-3x.png` (visible blocky grid + 8-bit sky banding).
- After (smooth blur): `.scratch/f11-movie-fill/after-2560x1080.png`, 3× crops `after-leftbar-3x.png`, `after-rightbar-3x.png` (smooth gradient, zero blocks/banding, matching ~0.30 ambient darkening).
- Verified Classic look (`--look=classic`, x-boss 2560×1080: identical bar luminance) and `--movie-fill=off` (pure 0/255 black bars).

## Cost (x-left, AMD Radeon RX 5700 XT, Vulkan, FSR 3 60 fps + FSR 1 ON)

Isolated 2560×1080 fill pass cost (16× repeats/frame at locked 800 MHz shader clock; exclusive run: `GPU during the run: others 0.0% on average, 0.5% at most, over 16 samples; GPU busy 27% on average; shader clock 800-800 MHz, memory clock 100-875 MHz; box CPU busy 11% on average, 23% at most`):

| Pass | GPU mean / p95 (per fill update) | Render thread | Budget |
|---|---:|---:|---:|
| Legacy 48×27 (before) | 0.011 / 0.011 ms | ~0.000 ms | — |
| Smooth blur (after) | **0.095 / 0.095 ms** (0.109 / 0.099 ms at 2560×1080 tmc) | 0.001 ms | < 0.15 ms GPU |

Live FSR 3 60 fps playback (`lva_us`, 8 s = 480 frames, 60 fps cap):

| Resolution & Fill | Dropped src / Repeated | Main work mean/p95/p99 | Render mean/p95/p99 | GPU mean/p95/p99 | Frame gap mean/p95/p99 | Shown interval mean/p95 |
|---|---:|---:|---:|---:|---:|---:|
| 2560×1080 `off` | 0 / 2 | 1.84 / 2.10 / 3.10 ms | 0.47 / 0.68 / 0.75 ms | 4.16 / 5.13 / 5.20 ms | 16.67 / 16.67 / 16.68 ms | 16.74 / 16.82 ms |
| 2560×1080 `legacy` | 0 / 2 | 1.78 / 2.00 / 2.42 ms | 0.48 / 0.69 / 0.77 ms | 4.10 / 4.83 / 4.91 ms | 16.67 / 16.67 / 16.67 ms | 16.74 / 16.83 ms |
| 2560×1080 `blur` | 0 / 2 | 1.76 / 2.01 / 2.27 ms | 0.45 / 0.67 / 0.74 ms | 4.30 / 5.06 / 5.41 ms | 16.67 / 16.67 / 16.67 ms | 16.74 / 16.81 ms |
| 1920×1080 `off` (excl.) | 0 / 2 | 1.88 / 2.13 / 2.25 ms | 0.51 / 0.70 / 0.82 ms | 3.00 / 4.57 / 4.74 ms | 16.67 / 16.67 / 16.68 ms | 16.74 / 16.80 ms |
| 1920×1080 `blur` (excl.) | 0 / 2 | 1.69 / 1.90 / 1.98 ms | 0.46 / 0.68 / 0.80 ms | 3.23 / 4.63 / 4.90 ms | 16.67 / 16.67 / 16.67 ms | 16.74 / 16.78 ms |

FSR 3 movies do not miss frames with or without the fill (`dropped_src=0`, 60.0 fps pacing held).

## Tests & checks

- EditMode: `tools/unity.sh test EditMode "MovieView|Viewport|DisplayChoice|OptionsPanel|FfxuKeys|PcSettings"` → **61/61 Passed** (0 failed, 0 skipped).
- Live F11 field + Esc menu (x-left Wayland desktop, `others 0.6%`): `--selftest-f11-fill --f11-field --devsave=7` → **PASS** (1280×720 ↔ 1920×1080 Borderless, 0 black frames, Settings › Display updated live `Windowed` ↔ `Borderless`, Settings › Controls listed fixed `Fullscreen   F11`). Also verified on x-boss with `ResizeGuard` re-applying `NorthWest` bit gravity on every toggle.
- Live F11 movie (x-left Wayland desktop & x-boss): `--selftest-f11-fill --f11-movie --devsave=22` → **PASS** (0 black frames, `LCI_jp.webm` kept playing frame 28 → 48 → 70).
- Privacy: `python3 -I tools/check-privacy.py` → `privacy: clean`.
- Merged `ffxu-dev` (`27776f2d`); cleaned remote run folders on x-left and x-boss.

## Files changed

- `unity/FFXUnity/Assets/FFXU/Runtime/DisplayChoice.cs`
- `unity/FFXUnity/Assets/FFXU/Runtime/FfxuKeys.cs`
- `unity/FFXUnity/Assets/FFXU/Runtime/UI/OptionsPanel.cs`
- `unity/FFXUnity/Assets/FFXU/Runtime/Media/MovieSideFill.cs` (+ `.meta`)
- `unity/FFXUnity/Assets/FFXU/Runtime/Media/Resources/FfxuMovieFill.shader` (+ `.meta`, `Resources.meta`)
- `unity/FFXUnity/Assets/FFXU/Runtime/Media/MovieView.cs`
- `unity/FFXUnity/Assets/FFXU/Runtime/SelfTests/F11MovieFillSelfTest.cs` (+ `.meta`)
- `unity/FFXUnity/Assets/FFXU/Tests/EditMode/DisplayChoiceFullscreenTests.cs` (+ `.meta`)
- `unity/FFXUnity/Assets/FFXU/Tests/EditMode/MovieViewFillTests.cs` (+ `.meta`)
- `unity/FFXUnity/Assets/FFXU/Tests/EditMode/FfxuKeysTests.cs`
- `unity/FFXUnity/Assets/FFXU/Tests/EditMode/RealDataIsolation.cs`
- `docs/dev-tools.md`, `unity/FFXUnity/Assets/FFXU/Runtime/Media/README.md`, `unity/FFXUnity/Assets/FFXU/Runtime/UI/README.md`

## Left in `.scratch/f11-movie-fill/`

Only `BRIEF.md`, `PROMPT.md`, `REPORT.md`, and the 6 cited before/after 21:9 screenshots (`before/after-2560x1080.png`, `before/after-leftbar-3x.png`, `before/after-rightbar-3x.png`). All temp player builds and run logs deleted.

## Owner check

1. Press **F11** in field, Esc menu (open Settings › Display), and during an FMV: switches cleanly between borderless fullscreen and your last windowed size/place with no black flash, saves the mode in Settings › Display, keeps the movie playing, and appears as fixed `Fullscreen   F11` in Settings › Controls.
2. Play an FMV on a widescreen/ultrawide window (21:9): the darkened ambient sidebars are now a smooth Gaussian blur with no blocky pixelation or banding, in both Remastered (with 60 fps FSR 3 movies on) and Classic, while `--movie-fill=off` still gives plain black bars.
