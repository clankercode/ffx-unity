ready 9060e73a1

# B515 sphere-grid-stats: collapsible statistics panel on the Sphere Grid (fix round 2)

## Fix round (lead send-back 00:2x)
- One fixed-column grid for every row and sub-row: 148px label column, one bar start/end,
  58px right-aligned counts, 64px right-aligned "+N left" (empty when none). Sub-rows indent
  only their label (16px inside the same column) and are full-height rows. Row min-height 19px,
  line-height 15px so descenders fit at every scale. Card alpha 0.98 in both looks (was 0.92).
- New EditMode layout test `StatsPanelRowsUseOneGridAtAllResolutions` (real Unity Yoga panel,
  both looks, 1280x720 / 1920x1080 / 2974x1338, scale 1.0 and InterfaceScale.Max): every row
  >= text line height, all bars share left/right x, all counts share a right edge, no overlaps.
  Red first (layout-red.log: card alpha 0.92; then bar 187.5 vs grid 202.5), green after the fix.
- Live self-test now expands every per-amount type before capturing.

## Feature (round 1, unchanged)
- Pure model `SphereGridStats.Compute(board, chr)`: per character nodes activated / total (803),
  %, takeable left, empty nodes; counts by type (HP, MP, 8 stats, Abilities split White/Black/
  Skill/Special, locks Lv.1-4) with per-amount sub-rows discovered from kind data, never
  hard-coded; "+N left" per type; party-anyone totals; player-filled counted as "Sphere-made
  (at most)". Lock/key counting shared with B508 via `SphereGridPlanner.CountLocksAndKeys`.
- Panel: bottom-left card, collapsed by default, remembered (`UserSettings.SphereGridStatsOpen`),
  T key (mod-conflict gated), toolbar "Stats [T]", own toggle; stamp-gated recompute only, pooled
  rows, zero per-frame allocation. Clear of inspector, toolbar and B508's preview.

## Tests (TDD, red first)
- Round 1 red1/red2 logs -> green; `SphereGridStatsTests` 6/6. Round 2 layout test red -> green.
- Merged tree (`9060e73a1`, ffxu-dev merged): `tools/unity.sh check` FFXU compile ok (check4.log);
  brief EditMode filter 178/178 passed, 0 failed (.scratch/unity-EditMode.JrG0qLWC.xml).
- Live (hidden x-boss, post-merge build): devsave 27 @1280x720 PASS (Lulu 14/803 1.7%, party 49,
  expanded count=10), devsave 109 @1920x1080 PASS (Tidus 94/803 11.7%, party 433), devsave 109
  @2974x1338 PASS. Panel numbers equal `SphereGridStats.Compute` in every run.

## Pictures (all read by me)
.scratch/xleft/stills-r2/720-02-stats-allexpanded-remastered.png (1280x720 Remastered, all expanded)
.scratch/xleft/stills-r2/720-03-stats-allexpanded-classic.png (1280x720 Classic, all expanded)
.scratch/xleft/stills-r2/720-04-stats-allexpanded-switched.png (1280x720, character switched)
.scratch/xleft/stills-r2/720-01-stats-collapsed-remastered.png (1280x720, collapsed)
.scratch/xleft/stills-r2/1080-02-stats-allexpanded-remastered.png (1920x1080, all expanded)
.scratch/xleft/stills-r2/2974-02-stats-allexpanded-remastered.png (2974x1338, all expanded)
Verified in each: no clipped descenders, one bar column, counts and "+N left" right-aligned,
opaque card over the grid.

## Not done / limitations
- "Sphere-made (at most)" is an upper bound: the snapshot keeps only current kinds, so a
  sphere-made node cannot be told apart for certain from an original of the same kind (119/803 on
  save 27, 129/803 on save 109). The panel prints this caveat.
- No gamepad binding (brief allows key or pad): T key + two click targets. Pad is a follow-up
  through the shared pad map.
