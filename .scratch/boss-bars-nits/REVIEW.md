land with follow-ups
reviewed head f981b32f2

B491 boss-bars-nits review (Opus, medium). ffxu-dev had not moved (8ffd75e94 is in the branch).

**Findings**
1. Warm-up (c6b635b60): runs once, AfterSceneLoad, can't throw (every step guarded, a missing shader is reported).
   It is not Classic-gated: it costs 1.1-13.6 ms at every boot. It warms only no-keyword variants; the filter draws
   UIR's keyword variants, and the lane's A/B shows no change (18-33 ms first frames either way). Its boot line said
   "warmed" for work that did nothing measurable. **Removed** (f981b32f2); the self-test hitch line stays, to measure
   the real fix.
2. Pad (39d063b79): one source of truth. `WatermarkBoxPad` derives from `WatermarkOuterRing`, `WatermarkSize` and
   `WatermarkBlurRadius`, the same values `WatermarkRingCopy` and the text shadow draw with. Both tests check the rect
   and the drawn view. Red first: the lane's red run failed the pad tests. Centre: the word stays at (tx, y), and the
   test compares it with a plain label at the same place. Plates don't move: they use the other pool and BoxPad is 0
   there. **Bug fixed** (4ebdd04ce): the translate was re-applied only when the word's place moved. A reused
   under-layer label whose pad changed at the same place (a watermark of another size, or the first pad on a label
   reused from a float letter) kept the old pad's translate, and the word drifted by the difference. A pad change now
   forces the translate, as the pad reset already did. This is rare (the bundled mod draws one watermark at a fixed
   size), so I made no test for it.
3. Cinzel pin (f0c74ed10): reads `Runtime/UI/Resources/Cinzel-Bold.ttf`, the file `ModFontRegistry` loads
   (Resources "Cinzel-Bold"), not a copy. A swap fails on 25-26/26 capitals (three other bundled fonts are tested).
   The C# and Python parsers handle numberOfHMetrics correctly: glyphs past it clamp to the last record, and the
   trailing left-side bearings are never read as advances. cmap 4 handles idRangeOffset; cmap 12 is supported. No game
   data in git (SIL OFL font plus a 26-number table). Minor: the "known" glyph ids in the third test are unused (only
   the advances are checked).
4. Alloc test (d11b2bd5a): it measures the real path: `TickDrawForTest` (plate fit + PlaceLabel + gradient slices)
   plus `FollowPlateWidth`. It warms 12 updates first and checks that squeeze and shrink are active. It uses
   `Allocations.LeastBytes` and `AllocCounter.Since`, and goes Inconclusive without a counter, as
   AllocationWindowsRuleTests requires (that rule test passed in the run).

**Hitch cause (follow-up, best lead)**: frame +0 allocates 207 KB and +7 allocates 4.98 MB, with 18-33 ms main work
at +4. The watermark is the first user of `ModFontRegistry.ResolveWatermark("cinzel")`. That call creates a new
1024x1024 dynamic SDF font asset (`CreateFontAsset(..., 64 pt, 24 px padding, SDFAA)`): its atlas texture and glyph
tables (~1 MB alpha8 plus managed arrays), then SDFAA rasterising of the glyphs at 24 px spread. The 4.98 MB is likely
TextCore's glyph or atlas buffers, or UIR's first blur render textures. The fix is to prewarm the watermark font asset
and its "FINAL FORM" glyphs at boot or battle load (`ResolveWatermarkAsset("cinzel").TryAddCharacters(...)`, as
PauseView does for its font). That needs a profiled player run, so I left it as a follow-up and did not fix it.

**Checks** (head f981b32f2): `tools/unity.sh check` compile ok; `check-test-filter.py` ok (2/2 classes);
EditMode `BossBar|HudNameFit|Watermark|Cinzel|UiFilterShaders|QuitCodes|SelfTestRetapGuard|FloatSortGuard|
AllocationWindowsRuleTests|UiOrderTests|TextCoreTestFonts`: 90 run, 90 passed, 0 failed. No live run: the one
drawing change is a rare re-placement and leaves the bundled mod's watermark unchanged.

**Follow-ups**
- Prewarm the watermark SDF font asset + glyphs (above), then re-measure with the hitch line.
- Owner check from the lane report (FINAL FORM glow fades on all four sides) still stands.
