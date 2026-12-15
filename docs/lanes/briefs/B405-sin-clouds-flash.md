# B405 sin-clouds-flash: single clouds flash in Sin's Sea of Sorrow

Owner report, build 195, Remastered, ×1. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves (none were copied).

1. `.scratch/owner-2026-12-15d/reports/2026-12-15_1947_sins02/` (Sin - Sea of Sorrow, map 203 `sins02`): "we get some flashing clouds here. much
   worse at higher speeds, but does happen at 1x (around 0:32 in this video, on RHS)
   ~/Videos/Screencasts/Screencast_20261215_194557.webm. the flashing should be pretty obvious at the start.
   affects individual clouds."

## What is known

- The owner's video is 39.7 s at 60 fps, 2394×1375. You may read it. Extract frames only into your own `.scratch/`
  and never commit them. The lead's contact sheet of 0.5-1.5 s is
  `.scratch/owner-2026-12-15d/sins02-frames/start.png` (main tree): single cloud puffs brighten and dim from frame to
  frame.
- The clouds are effect sprites over the sea of cloud (B339 sin-airship, B351 sins-speed, B352 sin-water). Worse at
  higher speed points at the update cursor / GPU effect blend (B27 game-frames, B383 `EffectBlend`, which can
  withhold triangle updates), at sort order, or at a per-update alpha/colour step that isn't blended. At ×1, also
  check sorting (B353 FloatSortGuard), depth or fog, and B331 light-flicker-1x.

## Do

1. Reproduce on a developer save in sins02 at ×1 and ×4. Measure per-cloud brightness frame to frame (a flicker
   detector on a fixed crop) before and after.
2. Find the cause and fix it for every effect of that kind (fix the class), not only sins02.
3. Write tests that fail first on the cause (blend/sort/alpha rule).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Effect|Fx|GameFrames|Flicker|AtOne|Sin|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sin-clouds-flash`, developer saves only: 60 fps clips at ×1 and
  ×4 before/after, plus the detector numbers. Run sweep `7 15 27`.
