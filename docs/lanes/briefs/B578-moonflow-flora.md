# B578 moonflow-flora: Remastered plants that fit the Moonflow, and calmer water plants

From the 2026-12-20 report audit (`.scratch/report-audit-2026-12-20/AUDIT.md`); B404 follow-up 1 ("Baaj underwater and
Moonflow are not done"). Owner reports, build 227, Remastered. Read only their text, screenshots, `map.png` and
`snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-20z/reports/2026-12-17_1353_genk00/` (Moonflow): "the remastered ferns don't really fit the
   local flora here -- we'll need to redesign the remastered flora for this region to keep the vibe consistent."
2. `.scratch/owner-2026-12-20z/reports/2026-12-17_1424_genk01/` (Moonflow): "the movement of the lillies and grasses
   here (int he water) are a bit too vigerous I think. moonflow is pretty chill atmospherically"

## What is known

- R9 flora, R6 foliage (sway), B100 kilika-flora, B404 macalania-flora (region sets; its brief has the Moonflow item
  added 2026-12-16), B531 flora-near-shrink, B141 foliage-distance. Region sets live with `FloraMacalania.cs` and
  friends; README 236 still says "Moonflow have no flora of their own yet".
- Design work: the bar is high (opus-for-design memory); B548/B549 are the model for a region round.

## Do

1. A Moonflow region set (`genk*` rooms): plants that fit the game's own Moonflow flora (its lilies, reeds, moonflow
   blossoms), preferring re-instanced game meshes over new cards, the way B549 does for Macalania.
2. Calm the sway of water plants (lilies, grasses in water) in the Moonflow, and check whether the same rule should
   apply to every water plant (fix the class: a still-water profile).
3. A choice gallery with per-shot compare against Classic and today's look (genk00, genk01, one more), listed in
   `galleries.html`; build what the owner picks, or, if the owner says nothing, the best one and say why.
4. Census of `genk*` rooms; cost before/after.

## Checks

`tools/unity.sh check`; filtered EditMode (`Flora|Foliage`) with `tools/check-test-filter.py`; live pictures and clips
with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/moonflow-flora` (x-left), developer saves only; sweep `7 15 27`.

## Owner rule

Visual only: no colliders, walk-mesh, camera-collision, map or game-state change.
