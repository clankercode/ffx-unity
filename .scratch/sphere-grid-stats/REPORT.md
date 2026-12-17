ready 45ae395e0

# B515 sphere-grid-stats: collapsible statistics panel on the Sphere Grid

## What changed
- `SphereGridStatistics`-style pure model `SphereGridStats.Compute(board, chr)` (new `SphereGrid/SphereGridStats.cs`):
  per character — nodes activated / 803 counted, percentage, nodes still takeable, empty nodes; counts by type
  (HP, MP, the eight stats, Abilities split by glyph colour into White/Black/Skill/Special, locks Lv.1–4) with
  per-amount sub-rows whose buckets are discovered from kind data (HP +200/+300, MP +10/+20/+40, Strength +1..+4…)
  and sorted by display amount — never hard-coded; "Strength +N left" still-to-gain per type; party-anyone totals.
- Panel in `SphereGridView`: bottom-left card, collapsed by default, state remembered
  (`UserSettings.SphereGridStatsOpen`), opened via T key (mod-conflict gated), toolbar "Stats [T]" and the
  panel's own toggle; one row per type with arrow-expanding pooled sub-rows; recompute only when the board
  stamp/character changes, zero allocation per frame. Clear of the inspector, toolbar and B508's preview.
- Lock/key counting extracted to `SphereGridPlanner.CountLocksAndKeys` and shared by the panel and B508's
  FillSearch (no copy). Self-test mode `--selftest-sphere-grid=stats` documented in docs/dev-tools.md.

## Tests (TDD, red first)
- red1.log: CS0103/CS0117 (model + shared counting missing) → green; red2.log: CS1061 (panel test seams
  missing) → green. Final suite: `SphereGridStatsTests` 6/6.
- Brief filter on the merged tree: 177/177 EditMode passed, 0 failed (`.scratch/unity-EditMode.L6r370Ue.xml`);
  `tools/unity.sh check` FFXU compile ok; check-test-filter passed pre-run. Live self-test PASS on devsave 27
  (Lulu 14/803, 1.7%) and devsave 109 (Tidus 94/803, 11.7%; switched Yuna 79/803), panel numbers equal to the
  model in both.

## Pictures (all read by me)
Collapsed and expanded at 1280×720 (Remastered + Classic) and 2974×1338 (Remastered, plus switched-character);
labels fully visible after widening the name column. 1920×1080 was not run — noted below.

## Not done / limitations
- Player-filled nodes are counted as "Sphere-made (at most)": the snapshot keeps only each node's current
  kind, so a sphere-made node cannot be told apart for certain from an original node of the same kind (119/803
  on save 27, 129/803 on save 109). The panel prints this caveat.
- No gamepad binding was added (brief allows key *or* pad): T key + two click targets. A pad binding is a
  follow-up through the shared pad map.
- 1920×1080 not exercised live; the panel is resolution-relative and verified at 720p and 2974×1338.
