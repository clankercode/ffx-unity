# B437 npc-over-2d: 3D characters drawn in front of 2D room art that should hide them

Owner reports, build 201, Remastered. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or
copy a report's saves.

1. `.scratch/owner-2026-12-16b/reports/2026-12-16_0348_genk06/` (Moonflow - South Wharf, map 235 `genk06`, ×2): "the
   npc in the background there (roughly where tidus is looking) is drawn in front of some of the 2d art. should
   probably be behind." The screenshot shows a man standing under the stall's awning, drawn over the painted posts.

## What is known

- The game sorts actors against the room's layered 2D art by its depth layers; FFXU's 2D room fill and depth
  (B51 room-aspect, B120 clear-gaps, B143, B174 backfaces, R13 rooms-3d) may lose a layer's depth for this art.
- Find which layer the post belongs to and why its depth doesn't hide the NPC, then census every 2D room for actors
  drawn in front of art the game draws over them (compare FFXU's sort with the game's own order per layer).

## Do

Fix the class (a layer-depth rule, not genk06), census before/after with the count of rooms affected, tests that
fail first for the depth rule.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Rooms|Layer|Depth|MapLayers|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/npc-over-2d`, developer saves only: genk06 at the owner's view
  in both looks before/after, two other rooms from the census; sweep `7 15 27`.

Runner: Opus high (pictures).
