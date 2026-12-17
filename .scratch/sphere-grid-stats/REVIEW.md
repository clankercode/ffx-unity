land with follow-ups
reviewed head efea0cc31e1dcedfd9de1dd4ef34f1c4d5cf1d70

# B515 sphere-grid-stats review (muse-ember-1.1, fix commits on top of merge 588c22dbe)

Model counts spot-checked by arithmetic on both saves from stills + logs (save 109:
HP 18/84 = 15/81 +200 and 3/3 +300, +13200 left; MP +880; summary 94/803 = 11.7%,
party 433, empty 224; save 27 Lulu: HP +15800, MP +1030, Strength +156 — all exact).
Creation-sphere kind indices verified against ff33 SPECIAL_PANELS research; ability
glyph split matches SphereGridIconAtlas colours; locks/keys extraction from B508's
FillSearch was faithful (diffed against pre-lane code). "Sphere-made (at most)" is
labelled in the row name and note, but the note itself was unreachable pre-fix (F2).

## Findings and fixes

F1 (cost, fixed 2f1ca4bb2): RenderStatsPanel gated recompute on AutoFillPlan.Stamp,
which hashes cursor position, link travelled flags and activation bits — it changed
every step of a sweep, recomputing the allocating stats model (lists/strings) mid-sweep,
plus a closure allocation per call. New ComputeStatsKey covers only what the model
reads (chr, node kind+actmask, sphere item/count/special), allocates 0 bytes (test
asserts), and is stable across cursor/link moves. Collapsed panel: early return, zero
cost; grid closed: no call. Still O(nodes+spheres) per frame while open (~880 mixed
steps) — acceptable, but a board-change counter would remove even that.

F2 (reachability, fixed efea0cc31): panel max-height 62% + overflow hidden + no scroll
meant expanded types, the locks line and the Sphere-made note were clipped unreachable
(visible in round-2 stills at 720p and 1080p; 1080p still cut mid-row). Body is now a
vertical ScrollView (hidden scroller); wheel over the panel stops propagation so the
grid never zooms under it; panel picking stays inside its box so grid clicks outside
it are unaffected. Post-fix still shows a clean clipped scroll viewport at the panel
edge (Magic +1 sub-row cut), proving the content now scrolls instead of being lost.

F3 (correctness edge, fixed 2f1ca4bb2): amount-0 stat kinds would bucket a "+0"
sub-row; skipped, matching BoardKind.HasBasicGain semantics.

F4 (visual, fixed 2f1ca4bb2): pooled rows showed blank arrows until first toggle;
RefreshArrow() now runs at construction.

Not fixed (follow-ups below): no pad binding for T; stats strings are hardcoded
English (kind names already English via BoardKind.StatName() across the grid UI, so
consistent, but the every-language layout claim is untested for stats labels — the
layout test uses English synthetic labels; 148px nowrap+ellipsis bounds the risk);
lock rows always read 0/N (locks cannot be activated — the row duplicates the locks
line); greyed arrows for amount-less types unverified visually; self-test fallback
expand branch is weak (expandedOk only covers the main path).

## Checks

- tools/unity.sh check: FFXU compile ok, exit 0 (pre-summary run; EditMode run below
  recompiled the final tree).
- check-test-filter.py with the brief filter + AllocationWindowsRuleTests|UiOrderTests:
  ok, selects both grown test classes.
- EditMode filtered run: 181/181 passed, 0 failed (TestResults.xml), including the 3
  new tests (ZeroAmountStatKindsFormNoBucket,
  StatsKeyIgnoresCursorAndLinkTravelledButSeesActivationAndCharacter,
  PooledRowsStartWithArrowGlyphsAndBodyIsScrollable) and
  StatsPanelRowsUseOneGridAtAllResolutions.
- Layout guard mutation spot-check on scratch branch scratch-sg-mutation (deleted after):
  widening .sg-stats-extra uniformly 64→96px still passed (correctly — still one grid);
  widening only sub-row counts to 84px FAILED as required ("bar of 'HP +200' ends at
  278.8, grid bar column ends at 305"). The guard is real.
- Live (post-fix): linux64 build exit 0; x-boss hidden run, save 109, 1920x1080,
  --selftest-sphere-grid=stats: stats PASS (Tidus 94/803 11.7%, party 433, empty 224,
  filledAtMost 129, locks [8,11,14,7], keys [12,17,17,1]); expand count=10 expandedOk;
  switch to Yuna agree=True 79/803. Still viewed:
  .scratch/xleft/02-stats-allexpanded-remastered.png — one column grid, opaque, clean
  scroll clip at panel edge, no layout regression. Box cleaned (xleft.sh clean).
- Waits logged in .scratch/build-waits/sphere-grid-stats.md (also copied to main tree).

## Implementer quality (muse-wonder-1.0, 2 rounds)

Well: pure model reading the board's own kind table (amounts never hard-coded), locks
counting shared with B508 instead of copied, honest "at most" labelling of the
upper-bound provenance count, pooled rows with string caching, TDD red→green including
a genuine layout test, live panel-vs-model agreement checks, merged ffxu-dev itself.
Badly: reused AutoFillPlan.Stamp as the change gate without reading what it hashes
(per-frame hash + mid-sweep recomputes); shipped a non-scrollable panel whose locks
line and note were unreachable and called the stills verified; blank initial arrows;
amount-0 bucket edge; weak self-test fallback branch.

## Follow-ups

1. Pad binding for the stats toggle (brief allowed key-or-pad; T + toolbar + toggle
   button exist today).
2. Localize stats strings via UiText and extend the layout test with longest-language
   labels ("Magic Def", lock lines).
3. Scroll affordance: the scroller is hidden — consider a fade/edge hint so expanded
   content below the fold is discoverable.
4. Lock rows could show remaining-only instead of 0/N.
5. Board-change counter to drop the per-frame stats key entirely (F1 residuum).

## Owner check

Open the Sphere Grid, press T (or the Stats button). Expand HP and Strength; switch
character with S/D and confirm the summary follows; activate a node and watch counts
and "+N left" move; wheel over the panel (it should scroll the panel, not zoom the
grid) and wheel over the grid (zoom stays); check at 720p that scrolling reaches the
locks line and the Sphere-made note, and that the "(at most)" caveat is readable.
