# B155 f11-movie-fill: F11 toggles fullscreen; a soft, high-quality movie side fill

Owner (2026-12-08 20:1x):
- "add: f11 should toggle full screen"
- "fix: when fmvs play on widescreen, the sidebars have like a pixellated blurry version, it should appear less
  pixelated / be a higher quality blur. with FSR 3 we shouldn't have any FPS issues when high fps fmvs are enabled."

Two small fixes in one lane.

## 1. F11 toggles fullscreen

- F11 is already withheld from the game (`FfxuKeys.Reserved`/`FixedWithheld`, gd-ffx's FullscreenKey) but nothing
  acts on it. Make F11 switch between the window mode the player chose (Settings › Display, `OptionsPanel.Modes`,
  `DisplayChoice`) and fullscreen: windowed → borderless fullscreen at the monitor's size; fullscreen → back to the
  last windowed size and place. Save the choice the way Settings saves it, so Settings shows the new mode.
- Works in every state (field, battle, menus, the Esc menu, movies, the title). `ResizeGuard` and the viewport/safe
  area (B11) must settle with no black frames; a movie keeps playing.
- Pad: none needed. Settings › Controls lists F11 "Fullscreen" as fixed (not rebindable), like F7.

## 2. The movie side fill

- Today (`Runtime/Media/MovieView.cs`, lane B11): beside a 16:9 movie, the frame is shrunk to a 48×27 render texture
  with one bilinear blit and stretched over the whole window, tinted 0.30. Stretching 48×27 to 2560 wide shows
  blocky steps: that's the "pixellated" look.
- Make it a smooth, high-quality blur: e.g. downsample in steps (½, ¼, ⅛) to about 240×135, then a separable
  Gaussian (or dual-Kawase) blur, drawn with bilinear filtering; a little dither to hide banding; keep the tint/
  darkening so the picture stays the picture. Update it once per shown movie frame (also the frame-generated FSR 3
  frames, or only real frames if that's indistinguishable; say which).
- Cost: the owner says FSR 3 60 fps movies must not drop frames. Measure on x-left with FSR 3 movies on (the
  default, `MovieFrameGen`), at 2560×1080 and 1920×1080: GPU and main/render-thread time for the fill (mean, p95)
  and the movie's own frame pacing before/after (`--selftest-movie-fsr3` or B119's checks). Budget: under 0.15 ms
  GPU at 2560×1080. If FSR 3 movies already miss frames without the fill, measure and report it separately (that's
  a finding for the lead).
- Classic and Remastered both use it; `--movie-fill=off` still gives plain black bars.

## Checks

- EditMode: the F11 mode switch (windowed ↔ fullscreen, last windowed size kept, saved), the fill's sizes from the
  window/picture aspect. `tools/unity.sh check`; `tools/unity.sh test EditMode "MovieView|Viewport|DisplayChoice|
  OptionsPanel|FfxuKeys"`.
- Live on x-left: before/after pictures of a movie at 21:9 (crop the bar, zoom 3×) under `.scratch/f11-movie-fill/`;
  F11 toggled during the field, a movie and the Esc menu; the cost table.

## When done

`.scratch/f11-movie-fill/REPORT.md`, first line `ready <sha>` (or `blocked <sha>`): what changed, pictures, cost,
files changed, tests, owner-check text.
