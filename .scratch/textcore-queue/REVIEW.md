land with follow-ups
reviewed head c5036a524

## Verdict
The cause is right and the class is fixed for EditMode: every one of the 16 bare font destroys (13 test files) goes
through `TextCoreTestFonts.Destroy`, and the per-test purge covers what runtime code destroys under a test. Two
robustness gaps in the helper and the source rule are fixed here (2 commits). Follow-ups are listed at the end.

## Cause (confirmed against the engine, not the package)
`UnityEngine.TextCore.Text.FontAsset` is not in `Library/PackageCache` in 6000.3: it is compiled into the editor's
`UnityEngine.TextCoreTextEngineModule.dll`. Read from that DLL's IL (read only):
- `RegisterAtlasTextureForApply(texture)` adds to `k_FontAssets_AtlasTexturesUpdateQueue` only when the id set
  `k_FontAssets_AtlasTexturesUpdateQueueLookup` was missing the id. The kerning and font-feature queues pair the
  same way (`List<FontAsset>` plus a `HashSet<int>` `...Lookup`). Adding a glyph to a dynamic font registers the
  atlas and (the font has new glyph indices) the font itself for kerning.
- `UpdateAtlasTexturesInQueue` reads `list[i]` for `i < Lookup.Count`, then clears both. A destroyed atlas throws
  `MissingReferenceException` there and nothing is cleared, so every later text layout throws until something
  purges the queue. That is release 202's stack (`FontAssetAtlasPopulation.cs:117` and `:129`).

## Checked
- Census (`git grep` on `ffxu-dev` and `HEAD`, `Tests/EditMode`): 16 bare destroys in 13 files before, 16 helper
  calls in the same 13 files now. No test destroys an atlas on its own. No PlayMode test touches a FontAsset.
- The source rule really catches the old way: with a scratch `if (_font != null)
  UnityEngine.Object.DestroyImmediate(_font);` put back in `KeyHintTests.cs`, the red run failed
  `NoEditModeTestDestroysAFontAssetWithoutTheHelper` with exactly `KeyHintTests.cs:448: DestroyImmediate(_font) (use
  TextCoreTestFonts.Destroy)`. Scratch edit reverted.
- Reflection names all match the DLL: the three queues, their three `...Lookup` sets and
  `UpdateFontAssetsInUpdateQueue`.
- Nothing under `Runtime/` changed (`git diff ffxu-dev...HEAD --stat`: `Tests/EditMode` and the report only).
- The hook is cheap: six reflection lookups and three short loops before each test, nothing more unless an entry
  was destroyed. It runs before a test's own `SetUp`, so a test whose own code poisons the queue still fails
  itself; it only hides which earlier test leaked. In the red run (566 tests) the net fired 8 times, each the test
  after a scratch bare destroy (2 entries: the atlas and the font), and for nothing else.

## Findings and fixes (each its own commit: b0f7497c3, ab1bc1b9e, on top of the reviewed head)
1. A dropped list entry without its lookup entry poisons every later layout, and the purge did that whenever a
   lookup was missing. Because the flush walks the list `Lookup.Count` times, a lookup left with a stale id makes
   `UpdateAtlasTexturesInQueue` throw `ArgumentOutOfRangeException` on every layout, and no purge repairs it (no
   destroyed entry is left in the list). `QueuesFound` did not cover the three lookup fields, so a Unity rename of
   one would have done this while the rename test stayed green. Seen in the red run: after
   `ThePurgeMovesAListEntryAndItsLookupEntryTogether` failed with "nothing drops without the lookup: Expected 0,
   But was 1", `TriangleHeaderLayoutTests.SphereGridTopBarStaysOnOneLineAtEveryAspectAndScale` and two
   `UiWarmGlyphsTests` died the same way in their `Dispose`. Fix: `Purge` changes a list entry and its lookup entry
   together and leaves both alone when either is missing; `Missing()` names the first internal not found and
   `QueuesFound` uses it; the test pins both.
2. The source rule read only the first declarator and a bare name. Probed with the rule's own regexes, it missed
   `foreach (FontAsset f in _fallbacks)`, `foreach (var f in ...)`, `_fallbacks.ForEach(f => ...)`, a LINQ clause,
   `DestroyImmediate((UnityEngine.Object)font)`, `FontAsset regular, italic;` (second name) and
   `var atlas = font.atlasTexture;`. Fix: the rule follows declarators, elements of a font collection, atlas
   textures taken from a font and a cast to `Object`. `TheSourceRuleCatchesTheOldWay` went from 3 of 11 to 11 of
   11; over all 320 EditMode files it reports nothing (15 files declare fonts).
3. Note only: `REPORT.md` says "15 FontAsset destroys in 12 test files"; it is 16 in 13.

## Checks
- Red run (before the fixes, with the scratch bare destroy): 566 tests, 559 passed, 6 failed (3 intended red
  tests and the 3 the lookup gap killed), 1 ignored.
- `tools/unity.sh check`: FFXU compile ok, exit 0 (editor fallback; no project-file stamp in this worktree)
- `tools/unity.sh test EditMode "BugReportDrag|Blitz|TextCore|AnywhereLoad|SphereGrid|Settings|KeyHint|UiWarm|BossBars|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`: 566 tests, 565 passed, 0 failed, 1 ignored (`HairColdPrepTests`, `[Ignore]`d). All 7
  `TextCoreTestFontsTests` pass and the three tests the lookup gap killed pass.
- The full suite was not rerun (the implementer's 4920/0/39 is at 502bc0961). Both fixes only change what the
  purge does when a lookup is missing or an entry is a real null, which 6000.3 never produces, and what the source
  rule reports.
- `ffxu-dev` moved 26 commits since the lane's base (368f05101); none touch the lane's files.

## Not verified
The player. `ModHudView.Dispose` (a mod reload) and `Ui.OnDestroy` destroy dynamic FontAssets mid-session through
`ModFontRegistry.ClearCache`. In EditMode an atlas dies with its font. If it does in play mode too, a font
destroyed while its atlas is queued (a glyph was added and no layout has run since) breaks every later layout in
the player the same way. Static reading only; no player run in this review.

## Follow-ups
- A five-minute PlayMode check of the case above; if it reproduces, `ModFontRegistry.ClearCache` should flush
  TextCore's queue before destroying (a runtime change, out of this test-only lane).
- Fail the leaking test, not just protect the next one: an `AfterTest` check that a test left no destroyed entry
  in the queues. Switch it on only after one full-suite run shows which tests trip it (the filtered sets here
  showed none).
- The rule reads text, so it still misses a font that arrives under `var` from a helper's return value, through a
  property, or under an alias of the type. The per-test purge absorbs those.
- Optional: one line in `docs/lanes/RULES.md` ("destroy a FontAsset through `TextCoreTestFonts.Destroy`"). Left
  out to avoid a conflict in a file every lane edits.

## Left in `.scratch/textcore-queue/`
`review/` (the engine IL dump, the regex probes, the red run's XML, order and net-probe log, the run logs), cited
above. The mirror's own EditMode result files are `tools/unity.sh`'s.
