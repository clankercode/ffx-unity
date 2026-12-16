# B459 airship-map-arrow: the airship's red arrow on the destination map is hidden by the sea

Owner reports, build 206, Remastered. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or
copy a report's saves.

1. `.scratch/owner-2026-12-16f/reports/2026-12-16_1016_hiku21/` (Airship bridge, destination select): "There are
   some rendering issues with the red arrow near the ariship when it's over the water, it's like the water is drawn on
   top of it."
2. `.scratch/owner-2026-12-16f/reports/2026-12-16_1017_hiku21/` (same screen, screenshot): "red arrow is now at top
   (under the help bar but easy to see). only 30-40% of the shape is visible. the top half is over water and much
   harder to make out."

## What is known

- The destination screen draws the game's 3D world map with the airship marker and a red arrow; Remastered water
  (R11/B127/B142, `Runtime/Look/Water/`) and Clear/SSR replace the sea surface. Likely our water pass draws after (or
  writes depth over) the marker, or the marker's sort/depth state is lost when our sea replaces the game's.
- Check Classic too: if Classic is right, the cause is ours.

## Do

1. Find why the sea covers the marker and fix the class: any game overlay/marker drawn above a surface our water
   replaces (world map, NavMap, minimap, airship screens) keeps its order. A census of overlay draws over replaced
   water if there are others.
2. A test that fails first on the ordering rule (render queue / depth state picked for markers over water).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Water|WaterRules|NavMap|Airship|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Pictures with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/airship-map-arrow`, developer saves only (an airship save at
  the bridge), both looks: the arrow wholly visible over sea and land. Sweep `7 15 27` if water drawing changes.
