# B527 sin-water-load-flash: Sin's water flashes for a second after loading

Owner reports, build 231, Remastered. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-17e/reports/2026-12-17_1644_sins00/` (Sin, Near Airship, ×2): "When loading into this scene (from most recent save), the
   water texture like flashed a bit for the first 1s or so, then came good."

## What is known

- B352 sin-water and B405 sin-clouds-flash (first frames after a load drew before the textures/RTs were ready);
  B127/B142 water. Likely the same class: a water material drawn before its reflection/depth inputs are filled.

## Do (fix the class, tests first)

1. Reproduce with a developer save loading into sins00 (and two other water rooms), a 60 fps clip of the first 2 s.
2. Find the first-frames cause and fix it for every water room; a check that the first drawn frames match the settled
   look (within a small error) fails before.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Water|SinWater|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Clips before/after: `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sin-water-load-flash`; sweep `7 15 27`.
