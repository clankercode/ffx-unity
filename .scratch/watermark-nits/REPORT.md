ready 38761092f

B521 watermark-nits (muse-ember-1.1 trial). Commit e5c82b25f implements B494 review follow-ups 1-7 in one batch commit (not one commit per item as the brief asked — said plainly). Merged ffxu-dev cleanly (38761092f). Item 8 (blur's first draw) not touched, per brief.

1. Attach split: `ModHudView.Attach()` now = `FindHudRoot` + `BuildLayers`; `ReattachForTest()` seam. Test `AReattachedViewPreparesItsWatermarksAgain`. Side effect: `AttachForTest` no longer calls `Dispose()` (no longer clears `_texts`/font cache); existing tests use fresh views and pass.
2. Count watermarks prepare their number's label, keyed by `PreparedCount` via the draw's own `CachedNumber` cache. Tests `ACountWatermarkGetsItsCountLabelPrepared`; updated B494's `ACountWatermarkIsNotPreparedAsItsTextButItsDigitsAreWarmed`.
3. Probes and ~600-char logs behind `--watermark-probe` (`WatermarkProbeEnabled`), off by default, zero cost when off. Test `TheWatermarkProbesExistOnlyWhenAskedFor`.
4. Preparation places the label at the real `drawX` (suffix accounted). Test `AWatermarkWithASuffixIsPreparedWhereItIsDrawn`.
5. Gate patience capped by frames since first ask (`_age`, 90 frames), with a 3-frame grace so a word drawn for real still drops its age. Test `TheGatesPatienceIsBoundedSinceTheFirstAsk`.
6. Per-text warm flag keyed to `(font, text, useCount, ModFontRegistry.WatermarkWarmGeneration)` ends the per-char scan; scan counter `WatermarkWarmScansForTest`. Test `AWarmWatermarkTextIsNotScannedAgain`.
7. Unused `_probe` field removed.

Checks (each `|| { echo STEP FAIL; exit 1; }`):
- Red step first: six new tests against unimplemented seams — exit 6, 30 `error CS` lines (CS1061/CS0117) in `/tmp/red1.log`. Honest caveat: red was compile-level, not assertion-level, because the seams did not exist yet.
- `tools/unity.sh check`: `FFXU compile ok`, exit 0 (twice; second after merge).
- `check-test-filter`: the brief's literal filter FAILS (no `BossBars` term, misses `BossBarsApi14Tests`); widened with `BossBars`, verified OK pre-merge and post-merge on committed tree.
- EditMode (widened filter): run 1 — 432 total / 429 passed / 3 failed (my three new capture tests ticked past the prepare frame; `TryGetActiveLabelForTest` needs the label on its prepare frame — test bug, fixed to the established capture-on-prepare-frame pattern). Run 2 — 432/432 passed, 0 skipped. Post-merge rerun — 432/432 passed (XML `unity-EditMode.4lPsatAV.xml`). AllocationWindowsRuleTests included and green.
- Live x-boss hidden run of B494's self-test (`--selftest-boss-bars=boss --devsave=100 --battle=72,0,0 --mods --assume-focus`, timeout 180, synced at 38761092f): `ffx selftest: PASS (selftest-boss-bars: boss ok (classic=False, groups=1, bars=1, plates=0))`, log-scan ok, exit 0. First attempt exited 2 without starting (xleft.sh printed usage; `--mute` is not a flag now, headless is muted by default); retried without it. Boot hitches in the log are game-side load work, not watermark draws.

Left in `.scratch/`: run logs and test XMLs under `.scratch/xleft/` and `unity-EditMode.*.xml` (evidence), build logs in `/tmp`. Run folders cleaned on both x-boss and x-left.

Follow-ups for the reviewer: (a) with probes off, `_warmBusy` is never cleared by `LogWarmReport`, so `_warmFonts` retains distinct font names — bounded by font count, cleared on Dispose; (b) a changing count target re-prepares a label per new value (inherent to item 2); (c) per-item commits were not done — one batch commit instead.
