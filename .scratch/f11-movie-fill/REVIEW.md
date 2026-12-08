review f11-movie-fill: land with follow-ups
f86f68be

# Review of B155 f11-movie-fill (Opus, independent)

Reviewed lane head 8156e1a8 (ready 27776f2d), merged ffxu-dev (c8507a8f, B150 party-picker etc., no conflicts;
native rebuilt and installed), fixed 2 bugs, added a test and a picture option to the self-test.

## Findings and fixes (one commit each)

1. **Bug, fixed b0340649: a quick F11 during the switch back to windowed lost the windowed size and place.**
   `OptionsPanel.ToggleFullscreen` (OptionsPanel.cs:1138) took the mode from the pending request but the size
   and place from the live window. That window was still fullscreen at the monitor's size and at (0, 0). Three
   quick presses (windowed → borderless → windowed, then F11 before the compositor answered) stored 2560×1080 at
   (0, 0) as the "last windowed" size. The next F11 back then opened a monitor-sized window in the corner. The fix
   is `OptionsPanel.ToggleSource`: while a request is pending, the toggle starts from that request's mode and size
   and reads no live place. Test: `DisplayChoiceFullscreenTests.QuickThirdPressDuringSwitchBackKeepsTheWindowedSizeAndPlace`.
2. **Per-frame allocation, fixed 0313c97a.** `ObserveWindow` (OptionsPanel.cs:958) ran from
   `WindowSizeKeeper.Update` on every windowed frame and read `Screen.mainWindowDisplayInfo`. `DisplayInfo`
   carries the display's name, so each read allocated a string, and it also read `Screen.mainWindowPosition`.
   It now records only the size per frame. The place and display are still read when the window leaves windowed
   mode (F11, and Settings' borderless apply in `ApplyWindow`), which is when they are needed.
3. Self-test additions (not product code): d3c01e8b adds `--f11-shot=PATH` (one picture of the movie and its
   fill before the toggles). f86f68be puts bare names in the run's data folder; my first runs wrote them into
   the shared player copy, and I moved them out of it. f86f68be is compiled but was not rebuilt or run live.

Checked and found right (no change):
- **F11 states.** It works in the field, the Esc menu with Settings › Display open (the row updates live) and
  during a movie (it keeps playing, frames 28 → 77 across the toggles, 0 black frames). It is blocked while
  Settings › Controls waits for a key (`FullscreenKeyAllowed`). A focused text field (name entry, bug report)
  does not block F11. F11 types nothing, so the toggle there is sensible, as in browsers.
- **Exclusive fullscreen on Linux** is already mapped to borderless. On Windows, F11 from Exclusive goes to
  windowed, and the next F11 goes to borderless, not back to Exclusive. That is acceptable and listed below.
- **Restoring the place.** It is clamped to the remembered display's work area, with a fallback to the current
  display. `MoveMainWindowTo` failing on Wayland is harmless: it is called once and the window stays where the
  compositor put it.
- **Pinned mode.** With `-screen-fullscreen` or `--window-mode` pinned, F11 toggles live and saves nothing
  (test `CommandLineWindowModeStillTogglesLiveWithoutOverwritingSavedFile`).
- **Old settings files.** No new settings fields were added (WindowMode already existed), so old files load.
- **Fill textures.** They are released when the movie ends, when the window resizes to 16:9, with
  `--movie-fill=off`, and in OnDestroy. They are kept across F7, which is right because both looks use the fill.
  The working targets fall back from half-float to `R8G8B8A8_SRGB`, which still decodes and encodes correctly.
- **Shader.** URP Core.hlsl with `#pragma target 3.5`. It compiles for the Vulkan player and ran live on Vulkan
  and on OpenGL Core (below). D3D11 was not built or run here (no Windows build).
- **IL2CPP.** No reflection or runtime code generation is added, and no delegate is handed to native code.

## Checks

- `tools/unity.sh check`: `FFXU compile ok` on the lane head, after the fixes, after the merge, and on f86f68be.
- `tools/unity.sh test EditMode "MovieView|Viewport|DisplayChoice|OptionsPanel|FfxuKeys|PcSettings"`: lane head
  61/61; after the fixes 62/62.
- Full EditMode once, after the merge and the fixes: 2109 total, 2099 passed, 0 failed, 10 skipped.
- `tools/xleft.sh sweep 7 15 27` (lane head): `3/3 self-checks PASS; 3 compared; 3 exact map/update matches;
  3/3 within 12/255; median / worst mean RGB difference: 6.895 / 9.278`.
- Lane self-test, `ffx selftest: PASS` every time:
  - Lane head: x-boss hidden `--f11-movie --devsave=22` at 2560×1080, and x-left `--f11-field --devsave=7`
    (Settings shown `Windowed ↔ Borderless`).
  - Fixed head c8507a8f: x-boss `--f11-movie` with `--look=remastered` and with `--look=classic` (2560×1080,
    Vulkan), x-left `--f11-field` (Vulkan, Wayland), and x-left `--api glcore --f11-movie` (OpenGL 4.6,
    radeonsi). All runs logged 0 black frames.
- Cost: **not re-measured.** My `--exclusive` fill bench waited the full 300 s for the GPU (other runs held
  x-left) and never started. I stopped my waiting process by PID. The lane's 0.095 ms GPU at 2560×1080 and
  "0 dropped source frames with FSR 3" stand unverified by this review. The per-frame allocation in the
  windowed keeper (finding 2) is fixed; the fill itself allocates nothing per frame (reused CommandBuffer,
  property block and RTs).
- Privacy: `privacy: clean` before every commit.

## Pictures (.scratch/f11-movie-fill/review-pics/, not tracked)

- `fill-remastered.png` and `fill-classic.png`: 2560×1080 (21:9), Luca movie, x-boss, Vulkan.
  `*-leftbar-3x.png` are 3× crops of the left bar.
- `fill-glcore.png`: x-left on OpenGL Core, 1861×1011 (bars are 32 px there).
- In both looks the bar is a smooth, darkened wash with no blocks. On the 3× crop's middle column, luma runs
  37..61 in 54-60 single steps, with the longest flat run 73-91 px. That is a gradient with dither, not banding.

## Owner check (unchanged in substance)

1. Press **F11** in the field, in the Esc menu (with Settings › Display open) and during an FMV. It should
   switch between borderless fullscreen and your last windowed size and place with no black flash, Settings ›
   Display should show the new mode, and the movie should keep playing. Settings › Controls lists
   `Fullscreen   F11` as fixed. Pressing F11 three times quickly should still bring back the same window size.
2. Play an FMV in a 21:9 window: the side bars are a smooth darkened blur in both Remastered and Classic, with
   no blocks or banding. `--movie-fill=off` still gives black bars.

## Follow-ups

- **Cost.** Re-run `--selftest-f11-fill --movie-fill-bench` with `--exclusive` on x-left when the GPU is free,
  and cite the GPU-others line.
- **FSR 3 frames.** The fill re-runs on every FSR 3 generated midpoint frame, since `presentKey` changes.
  That doubles a roughly 0.1 ms pass. Updating on real frames only would likely look the same; worth a
  side-by-side clip.
- **Minimise.** The fill's 5 render targets (a few MB) stay allocated while the window is minimised during a
  movie (B81). Release them with the other targets when minimised.
- **Windows Exclusive.** F11 from Exclusive returns to borderless, not Exclusive. Decide whether F11 should
  remember Exclusive.
- **Test hygiene.** `ResetDisplayForTest` resets RunDisplay, the toggle and the apply state, but not the static
  `OptionsPanel.Sizes` watch, which `ToggleFullscreenCore` changes. That is harmless today (only these tests
  touch it) but it should join the reset. The `RealDataIsolation` hook belongs to this lane: it is needed so
  the new static toggle state doesn't leak between tests.
- **D3D11** is untested (no Windows build).
