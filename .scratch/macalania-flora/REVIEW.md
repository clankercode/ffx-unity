land with follow-ups
reviewed head 448656d76

# B404 macalania-flora, round 4: Opus-high review and fixes

## Merge
- Merged ffxu-dev twice: 371c4eb72, then 6eb997c8e at 6547d9b57.
- Both merges kept both sides, with no conflicts.
- ffxu-dev has since moved to 09426d040. `git merge-tree` shows that merge is also clean.

## Findings (all fixed)
1. `Runtime/Look/Foliage/FoliageRuntime.cs:1290` `Median(List<float>?)`
   - It sorted floats with the Mono `List.Sort()`, which breaks rule B315 (FloatSort only).
   - FloatSortGuard missed it because its regex did not match the nullable `List<float>?`.
   - Fix 90ce2f71f:
     - Median now calls `FFXU.Runtime.Effects.FloatSort.Sort`.
     - `Tests/EditMode/FloatSortGuardTests.cs:35,46` now see `float[]?`, `List<float>?` and `x?.Sort()`.
     - New sample assertions cover the nullable forms.
   - The widened guard failed first, on `FoliageRuntime.cs line 1293: values`.
2. `Runtime/Look/Flora/Resources/FloraCrystal.shader:104` rim was `pow(1 - abs(dot(n, eye)), 2.5)`.
   - |dot| of two normalized vectors can round just past 1. The pow base is then negative and the rim is NaN.
   - On Vulkan or OpenGLCore that pixel goes black or spreads through MSAA resolve and SSAO.
   - Fix 0fd816df9 puts `saturate()` on the base.
   - Test `FloraMacalaniaTests.cs:446 EveryPowInTheCrystalShaderTakesAClampedBase` parses every `pow(` in the shader. It failed before the fix and passes after.
3. The census numbers could not be recomputed from shipped code. Only `tools/scene-census.py` produced them, and nothing checked that the Python copy matched `SceneClassifier.cs`.
   - Fix b94168c30 adds `SceneClassifierTests.cs:448 TheCensusOfEveryRoomIsRecomputedByTheClassifier`. It feeds every census material through the C# `SceneClassifier`.
   - It needs `FFXU_SCENE_CENSUS_DIR` and calls Ignore without it.
   - Result: 224 rooms, 23 regions, 14,088 materials, 0 wrong kinds.
   - 2 materials (djyt00 m4, mihn05 m68) sit on GreenHueMin = 55 only because the census stores hue rounded. The test allows a hue edge to fall within 0.1.

## Checks by question
1. **General.** `FloraRegions.cs:29` maps region "macalania" to its set; the set does not come from a room list.
   - `SceneClassifier` reproduces the census on all 23 regions, including Kilika, Besaid, Djose and Mihen. It did not crash and classified nothing wrong.
   - At runtime the classifier only runs when the room's region has a set. Today that means Macalania only.
2. **Nothing else changes.**
   - klyt01 keeps 36,676 blades (1.01×). The r4c before/after pictures match.
   - Besaid and Classic take no new path: Default and Classic return at the top of ComputeRegionSet.
   - FloraVines/FloraVine.shader changes apply only when the Macalania set is active, so Kilika is unchanged.
   - mcfr13 changed by 6.6%. The picture shows the Kilika vine leaves removed, which agrees with the report.
   - **Baaj (underwater) and Moonflow are NOT done.** They have no region entry, so they keep Default. See follow-ups.
3. **FoliageRuntime.**
   - The worker calls no Unity API. It works on arrays copied on the main thread.
   - Textures: the lane adds no CPU read-back and no readable copy.
     - Pieces and strands sample the room's own `_Tex` on the GPU through a MaterialPropertyBlock.
     - Mean colours and hue come from the existing `FoliageRules` texel measurement (MeanR/G/B, `FoliageRules.cs:223`), which the lane does not change.
     - No new texture memory.
   - Results come back through RoomSetup and are applied on the main thread (asset step case 8, around line 3385).
   - The Cts is cancelled and disposed on a room change, F7 and quit (lines 1821-1822). The worker checks for cancellation at lines 1111 and 1246.
   - `_crystal?.Clear()` runs in the clear path and `_crystal?.Dispose()` on teardown, so no pieces are left behind after a fast room change.
   - No per-frame allocation: AllocationWindowsRuleTests passed.
   - FoliageRevealHold only gains `RegionSet` reach (420/240 m × scale, `FoliageRevealHold.cs:44-46`), the bushes' reach. That is still right, and its tests pass.
4. **Shader.**
   - It has UniversalForward, DepthOnly and DepthNormals passes, so SSAO sees the pieces.
   - It uses the shared ClassicSurface Fog and Curve and the target-4.5 StructuredBuffer path, which works on OpenGLCore and Vulkan. MSAA has nothing specific to this shader.
   - A zero-area window gives a constant UV, not NaN, and `max(..., .03)` guards every divide.
   - There is no ShadowCaster pass (the pieces cast no map shadow) and no underwater variant. Both are follow-ups and neither is a fault for Macalania.
5. **Cost.** The report's numbers are main-thread work minus waits, plus render thread and GPU, as RULES asks.

   | Room   | GPU (ms)      | Main (ms)   | Render (ms) | Set's own GPU (ms) |
   |--------|---------------|-------------|-------------|--------------------|
   | mcfr00 | 2.451 → 2.660 | 2.14 → 2.26 | 0.96 → 1.05 | +0.230             |
   | mcfr03 | 2.364 → 2.575 | 2.01 → 2.08 | 1.04 → 1.19 | +0.217             |

   - The 61-247 ms worker is off the main thread. Uploading the results costs 1-3 ms on the main thread.
   - The worst crystal frame is 7.3 ms in mcfr00, during the room-load reveal hold. That is not a hitch in play.
6. **Tests.**
   - Each of the three new tests failed first.
   - The census test runs the shipped C# classifier, not the Python copy.
7. **Fixes.** Three, each in its own commit with its test (above).

## Checks run
- `tools/unity.sh check`: ok.
- `python3 -I tools/check-test-filter.py`: ok, selects all 4.
- EditMode `Flora|Foliage|SceneClassifier|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|RealDataIsolation`, with `FFXU_SCENE_CENSUS_DIR` set: 5974 tests, 5931 passed, 1 failed, 1 inconclusive, 41 skipped.
  - Failed: `TheInstalledPluginExportsEveryImportedEntryPoint`. The worktree's installed plug-in lacks 5 exports from B516/B517 (ffxu_magic_urn_record, ffxu_soundtrack_*). That comes from merging ffxu-dev into a worktree whose plug-in was not rebuilt. This lane changes 0 native lines; a rebuild clears it.
  - Inconclusive: `TheRealDataFolderIsUnchangedByTheRun`. Another FFXU player (PID 1969613) was saving into the real data folder during the run.
  - The skips are the usual real-model and game-present tests.
- No live pictures or sweep:
  - The rim fix only changes pixels that were NaN.
  - The FloatSort fix gives the same median, since the order is the same for finite floats.
  - The census test is test-only.
  - Nothing else that is drawn changed.

## Follow-ups
- **Baaj underwater and Moonflow** (named in the brief): add region entries and sets. Baaj needs an underwater variant of FloraCrystal or of the region set.
- Run the classifier at runtime for every region, not only regions with a set, so it can be reused (the owner's direction).
- FloraCrystal has no ShadowCaster pass, so the crystal casts no map shadow.
- The report's open items: mcfr04 shards are dark (0.75×) and mcfr00 sprays are dark.
- scene-census.py should store hue unrounded, or the census test should keep its 0.1 edge allowance.
- Rebuild and install the native plug-in in the worktree before landing, or rely on the lead's post-land native step.

## Owner check
Macalania woods (mcfr00 at your usual view, mcfr03):
- The textured crystal leaves, sprays, flowers, shards and motes should blend into the room's own crystal and blue light, with a soft glow.
- No black specks should appear at piece edges.
- Kilika (klyt01) should look the same as before.
- In mcfr04 the shards may look dark, and in mcfr00 the sprays may look dark; both are known.

## Implementer quality
- The work is solid and general. The region rule and the reusable classifier come with a census, and the worker hand-off and cancellation are correct.
- The misses were rule-level: a Mono float sort (hidden by a gap in the guard), an unclamped pow base, and census numbers no shipped code could reproduce.
- Baaj and Moonflow from the brief were left without being called out as not done.
