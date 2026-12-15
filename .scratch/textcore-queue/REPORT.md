ready 502bc0961

# textcore-queue: EditMode tests leave TextCore's update queues clean

## Cause
TextCore keeps static queues of pending work for the next text layout (FontAsset.k_FontAssets_AtlasTexturesUpdateQueue,
plus the kerning and font-feature queues). Adding a glyph to a dynamic font (TryAddCharacterInternal, the path text
layout takes) queues its atlas for Apply(). Many EditMode fixtures create a temporary FontAsset, lay out text, then
DestroyImmediate the font, which also destroys its atlas, but the atlas stays in the queue. The next test's first text
layout calls FontAsset.UpdateFontAssetsInUpdateQueue -> Texture2D.Apply on the destroyed texture and throws
MissingReferenceException. In release 202 this hit 24 BugReportDragTests after the Blitz fixtures. Which test breaks
depends on fixture order, so this is a class bug. Runtime code (ModFontRegistry, Ui) also destroys FontAssets under
tests, so a test-side helper alone doesn't cover the class.

## Fix (tests only, nothing that ships)
- New Tests/EditMode/TextCoreTestFonts.cs: Destroy(font | list) flushes the queues, destroys, then purges.
  PurgeDestroyed() drops destroyed or null entries from all three queues and their instance-id lookups by
  reflection. It never throws, and it does nothing if Unity renames the fields (QueuesFound reports false then).
- RealDataIsolation.BeforeTest (the assembly-wide per-test action) calls TextCoreTestFonts.PurgeDestroyed(), so a
  destroyed atlas left by any test or runtime code can't break the next test.
- All 15 FontAsset destroys in 12 test files now go through the helper: AnywhereLoadPopup, BattleEndGearExchange,
  Blitz (semi/bold), BugReportDrag (its local reflection flush removed), EquipmentMarksSteadySize, KeyHint,
  ModdingCheatToast, ResultsGearRows, SensorOverkillLayout, SettingsChoiceGroups, SphereGridLabelLayout (font +
  fallbacks), TriangleHeaderLayout, UiWarmGlyphs (x2).

## Tests (TextCoreTestFontsTests, 6)
- AFontDestroyedWithItsAtlasQueuedBreaksTheNextLayoutUntilPurged: queues a font's atlas, destroys it the old way,
  and asserts that the next layout's flush throws MissingReferenceException (the release 202 failure). After
  PurgeDestroyed the same flush passes. The fault and the fix are both shown in one test.
- TheHelperDestroysAQueuedFontWithoutLeavingItsAtlas, TheHelperToleratesNullAndAlreadyDestroyedFonts,
  TheQueuesAreFoundByReflection (fails if a Unity upgrade renames the internals).
- NoEditModeTestDestroysAFontAssetWithoutTheHelper: a source guard over Tests/EditMode that fails on
  Destroy/DestroyImmediate of a name declared or created as a FontAsset unless it goes through
  TextCoreTestFonts.Destroy. TheSourceRuleCatchesTheOldWay pins the guard on the old call patterns.

## Proof
- tools/unity.sh check: FFXU compile ok.
- Filtered EditMode (TextCore|Blitz|BugReport|AnywhereLoad|...|UiOrderTests): 534/534 passed, 0 failed.
- Full EditMode on 502bc0961 (ffxu-dev merged in at 368f05101): total 4959, passed 4920, failed 0, skipped 39 (ignored).
