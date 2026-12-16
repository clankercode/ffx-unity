# B474 bridge-shadow: Oldroad bridge casts only its struts' shadow

Owner report, build 214, Remastered, Third-person camera. Read only its text, screenshot, `map.png` and
`snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-16h/reports/2026-12-16_1832_mihn05/` (Highroad - Oldroad North, map 116 `mihn05`): "The bridge's shadow here is
   incomplete (just the struts underneath)". The screenshot (from above) shows the zig-zag strut shadows on the path
   under the wooden bridge, but no shadow of the deck or rails.

## What is known

- Room shadows: R7 shadows, B149 room-shadows (6 fault classes over 78 rebuilt rooms: caster trim, unreadable meshes),
  B165 shadows-outlines, B401 calm-lands-grass-shadows. The deck is likely excluded as a caster: back-face/single-sided
  planks, a transparent/alpha-tested material, a layer or "2D/sky" classification, or the caster trim treating it as
  floor.

## Do

1. Find why the deck isn't a caster (material, culling, classification) and fix the rule for the class: every opaque
   or alpha-tested room mesh above the walk mesh casts, two-sided where the game draws it two-sided.
2. Census all rooms for meshes over the walk mesh that don't cast; list before/after counts. A test that fails first
   on the rule.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Shadow|RoomShadow|Caster|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live pictures, developer saves only (map jump to 116 if no save stands there), both looks,
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/bridge-shadow`; sweep `7 15 27` exact; GPU cost against HEAD.
