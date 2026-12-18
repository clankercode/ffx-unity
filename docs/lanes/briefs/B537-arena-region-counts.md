# B537 arena-region-counts: a region is done only when every fiend has 10/10, and real names for areas 11, 13, 14

Owner reports, build 243, Remastered, Omega Ruins (`omeg00`), Arena Helper mod (B506/B535). Read only their text,
screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-18f/reports/2026-12-18_1039_omeg00/`: "macalania shows as 10/10 (fiends) but also that
   iguion is at 9/10 (captures) and xiphos at 8/10. So macalania is wrong, it should show 8/10."
2. `..._1040_omeg00/`: "calm lands is wrong the same way; should show as 4/9. Note: We can include an unknown count
   when the number of unknown fiends is >0. But the overall progress for a region should be whether each fiend has
   10/10 captures, not whether a fiend is known or not."
3. `..._1041_omeg00/`: "stolen fayth cavern should be 6/9. Like the 9/9 and grayed text implies that region is DONE,
   but it is not done."
4. `..._1042_omeg00/`: "Area 14 is Omega Ruins btw. Area 11 sounds like Gagazet." `..._1043_omeg00/`: "Area 13 is
   Inside Sin". (The field counter in the shot reads "Area 14 9/10".)

## What is known

- Arena Helper: `StreamingAssets/mods/arena-helper/window.lua` (Regions tab cards: captured/total from
  `ffxu.area_progress`, dimmed when "every fiend is caught") and `counter.lua` (field counter, "Area N" fallback).
  `area_progress` counts fiends caught at least once (the game's Area Conquest unlock rule), not fiends at the
  arena's max (10).
- Area names come from the keeper screens (`ffxu.state.arena.area_names`, API 50); three areas have none there, so
  they fall back to "Area N".
- Completionist (B400) has an arena captures row; check whether it uses the same count.

## Do

1. One rule for every place that shows a region's progress (Regions cards, the field counter, the dim/done state,
   Completionist if it counts regions): done = fiends at their arena max / fiends in the region. When some of the
   region's fiends are still unknown (never met), show that count too (e.g. "8/10 · 2 unknown"), without changing
   the done count. Fix the class: grep every consumer of `area_progress` and the counter.
2. Names for areas with no keeper-screen name: find them from game data (the arena list, encounter regions, the
   B506/B535 region census), not hard-coded guesses. The owner says 14 = Omega Ruins, 13 = Inside Sin, 11 likely
   Mt. Gagazet: confirm each from data; use the game's own place names in the player's language.
3. Tests that fail first: the region rule on number-only fixtures (a region with one fiend at 9/10 is not done;
   unknown fiends counted apart), and the name fallback for areas 11/13/14.

## Checks

- `tools/unity.sh check`; `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"` then
  `tools/unity.sh test EditMode "<filter>"` (start from `ArenaHelper|ArenaRegion|CaptureHelper|Completion|Modding|AllocationWindowsRuleTests|UiOrderTests`).
- Live on x-boss hidden, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/arena-region-counts`, a developer save with arena
  progress (the B506 self-test's), Regions tab open: stills of the cards and the counter. List them in REPORT.md.

## Not this lane

- The window collapse (B538).
