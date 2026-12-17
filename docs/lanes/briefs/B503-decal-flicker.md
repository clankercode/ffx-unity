# B503 decal-flicker: a wall glyph flickers and clips when the camera moves (Omega Ruins, Third camera)

Owner report, build 219, Remastered. Read only its text, screenshot, `map.png` and `snapshot.txt`; never load or
copy a report's saves.

1. `.scratch/owner-2026-12-17b/reports/2026-12-17_0057_omeg00/` (Omega Ruins, omeg00, camera Third): "strong flickering when moving camera for this
   glyph + can see clipping atm." The screenshot shows a green glyph panel on a carved wall beside Tidus; its lower
   left corner sticks out past the wall.

## What is known

- Camera mode Third (B26/B41/B115: FFXU's own camera, own near/far planes; the game camera has the game's). A
  coplanar decal (glyph panel on a wall) that z-fights only in FFXU's cameras points at depth precision: a near plane
  much closer than the game's, or a far plane much farther, or the decal's own depth bias lost in the port.
- "Clipping": a corner sticking out past the wall, maybe the glyph's own mesh, maybe the Remastered relief
  (B113 relief-strength) pushing the wall surface back.

## Do

1. Find the cause with numbers: the near/far planes for Game, Third and First in this room, the glyph's distance to the
   wall, and whether Classic and the Game camera flicker too (they should not).
2. Fix the class: every coplanar layer in every room (glyphs, signs, posters, decals) stays stable in FFXU's own
   cameras. If it is the planes, set them from the scene's depth like the game's, never by a fixed tiny near plane; if
   it is a lost bias, restore it for all such layers.
3. A census: rooms whose models have coplanar layers (same plane within a small distance), checked for z-fight in Third
   at a few distances (depth gap in units of depth-buffer steps).
4. Tests that fail first (EditMode) on the plane choice/bias rule.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "<classes you touch>|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`
  and `python3 -I tools/check-test-filter.py` on it.
- Live on x-left with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/decal-flicker`, developer saves only (one in Omega Ruins
  if any; else another room with a wall glyph): a 60 fps clip panning the Third camera across the glyph, before and
  after, and a crop. The lead looks at them (you don't read images); count flickering pixels between frames as your own
  measure. Sweep `7 15 27` (drawing changes).

Runner: DeepSeek-Flash (trial); Opus-high review; the lead checks the pictures.
