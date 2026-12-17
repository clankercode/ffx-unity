# B515 sphere-grid-stats plan

1. TDD model: add `SphereGridStatsTests` first (synthetic board): totals/percentages,
   anyone-activated, per-stat amounts from kind data, stat-left, ability glyph colours,
   locks by level vs key spheres via shared planner counting, empty nodes, and
   player-filled kinds counted apart from original nodes. Run and record RED.
2. Extract B508 lock/key counting into a shared `SphereGridPlanner.CountLocksAndKeys`
   helper used by both AutoFill and stats; implement `SphereGridStats.Compute(board, chr)`
   in `Runtime/UI/SphereGrid/SphereGridStats.cs`. Player-filled rule: the snapshot has
   no original-kind marker (save stores current kind only), so creation-sphere kinds
   (SPECIAL_PANELS set) are reported apart as "Sphere-made (max)" with the limitation
   named in code/panel/report; never claim exact provenance.
3. Panel in `SphereGridView` + USS: right/below dock card in `_dockArea` (clear of left
   inspector/B508 preview and right game panel), collapsed by default, persisted
   `UserSettings.SphereGridStatsOpen`, toolbar button + free key/pad-safe shortcut,
   pooled rows (name, activated/total, bar, expand arrow), per-amount sub-rows,
   recompute keyed on board stamp + character (never per frame). View tests for
   collapsed default, persistence seam, expand/collapse of two type rows.
4. Live self-test mode `stats` in SphereGridSelfTest: open grid+panel, expand two
   types, switch character, compare panel text to model, PASS lines; build linux64,
   run hidden x-boss devsave 27 and 109, pictures collapsed/expanded at 1280x720 and
   2974x1338 both looks; inspect pictures (note image-reading limits honestly).
5. Checks per brief with STEP FAIL guards; merge ffxu-dev; privacy check; commits;
   REPORT.md; clean run folders; message lead.
