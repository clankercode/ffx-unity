# B401 calm-lands-grass-shadows: shadows on the Calm Lands grass tufts look wrong

Owner report, build 194, Remastered, ×3. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves (none were copied).

1. `.scratch/owner-2026-12-15d/reports/2026-12-15_1809_nagi00/` (Calm Lands - Central, map 223 `nagi00`, on the chocobo): "shadows on the calm
   lands grass here don't work right."

## What is known

- The screenshot shows FFXU grass tufts in rows on a sunny slope. The chocobo's shadow falls on the ground, but the
  tufts look pasted on: no shadow under or from them, and the tufts inside the bird's shadow stay lit. Zoom in on
  the lower-left quarter first.
- Grass: `Runtime/Look/Foliage/` (R6, B141, B165 shadows-outlines flipped grass normals, B143 prepass). Shadows:
  R7, B149 room-shadows, `Runtime/Look/GroundShadows/` (B57 blob shadows).
- Likely causes: grass doesn't sample the main-light shadow map (receive), or its alpha-cut cards don't cast; a
  normal or bias mistake could also do it. Find out which before changing anything.

## Do

1. Reproduce in nagi00 on a developer save with the sun low and high. Take pictures of the tufts in and out of a
   character's shadow.
2. Fix the class: every grass and flora kind should receive the room's shadows (and cast where that's cheap) in
   every outdoor room. Do the same census over the rooms that use grass. Classic stays untouched.
3. Write tests that fail first, e.g. a shader or material rule that every foliage pass has the shadow keywords.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Foliage|Flora|Shadow|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/calm-lands-grass-shadows`, developer saves only: before/after
  pictures in nagi00 and one other grass room, both looks. Run sweep `7 15 27`. GPU cost with the change (mean + p95).
