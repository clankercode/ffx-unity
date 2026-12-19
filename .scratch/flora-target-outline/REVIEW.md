land with follow-ups

# B563 flora-target-outline: review (glm-5.4, medium)

Reviewed `4b3ae959e` (report f65cb560d) on `lane/flora-target-outline`. ffxu-dev moved during the review, so it is merged
(da3966cfa: 14 commits of the game-over self-test lane, no file in common). The code is right and the census test is real.
What the lane does not change is any draw: the outline never draws the ground. Two small fixes, both in tests and docs.
Paths below are under `unity/FFXUnity/Assets/FFXU/` unless they start with `tools/` or `docs/`.

## Findings

1. **No draw changes today, so follow-up (d) has no case as written.** `Runtime/UI/Battle/BattleTargetOutline.cs:463-481`
   and `:634-636` draw only the battler renderers collected in `_entries` (`:221`), with the scene depth bound (`:613`).
   Map and ground geometry never goes through TargetMask, and field flora is parked on `/btlmap/` in battles (B427), so a
   battle ground is ClassicMap. `docs/lanes/BACKLOG.md:114` ("a battle target behind lake or moss ground may show its
   outline through it") cannot happen as the game is built now. The UsePass is still the right class fix: a renderer
   wearing one of the four shaders would take ClassicMap's pass instead of the outline's fallback pass (`:481`, `:636`).

2. **UsePass names are exact, and a missing or renamed pass fails.** `UsePass "FFXU/Classic/Map/TARGETMASK"` and
   `…/TARGETID` at `Runtime/Look/Flora/Resources/FloraLakeMap.shader:149-150`, `FloraMossMap.shader:147-148`,
   `FloraPathMap.shader:149-150`, `Runtime/Look/Foliage/Resources/FoliageMap.shader:154-155` match `FFXU/Classic/Map`'s
   `Name "TargetMask"` (`Runtime/Shaders/Resources/ClassicMap.shader:152`) and `Name "TargetId"` (`:173`) in the form
   Unity stores them. Mutation: with one UsePass line deleted locally the census test fails, not falls back
   ("FFXU/Flora/PathMap is missing TargetMask | Expected: greater than or equal to 0 | But was: -1",
   `.scratch/unity-EditMode.7UTBWdj6.xml`); restored. A rename inside ClassicMap fails at
   `Assets/FFXU/Tests/EditMode/FloraLakeTests.cs:413`.

3. **Classic look untouched.** ClassicMap.shader has no diff, the four shaders are Remastered-only, and the implementer's
   linux64 build log (`.scratch/unity-BuildLinux64.log.n9QiCwJa`) compiles the two passes once, under ClassicMap (the
   four shaders list 4 passes each, ClassicMap 6), with 0 shader errors.

4. **UnityPerMaterial: one layout per shader, the UsePass'd passes included.** Every pass of the four map shaders
   includes its surface file (`FloraLakeMap.shader:79,100,123,144`; `FoliageMap.shader:79,103,126,149`), and each of
   those includes `Runtime/Shaders/ClassicSurface.hlsl`, the file ClassicMap's passes use. The nine float-move shaders
   include it in HLSLINCLUDE and none declares a second buffer. The 15 moved names (`ClassicSurface.hlsl:53-54`) are
   Properties in those shaders (`_SkinMean/_SkinGlow/_SkinLight` are Vector, the other 12 Float) and none is declared
   loose anywhere. The two other `_Tint`s are in their own buffers, in shaders that do not include the file
   (`Runtime/Map/Resources/MapSurface.shader:34`, `Runtime/Field/ClickToMove/Resources/FfxuWalkMarker.shader:46`).
   The buffer is 96 B larger for each of the 19 shaders that include the file. `_InstanceBase`, `_HeroToWorld`, the vine
   floats and `_FoliageGrassDebug` stay outside, as the report says.

5. **The moved floats are all set through MaterialPropertyBlocks, so nothing was ever going to batch.** No moved name is
   set with `Material.Set*` or `SetGlobal*` anywhere under `Runtime`; every draw sets its values on a block:
   `FloraBushes.cs:175-189`, `FloraCover`'s `FloraGroundCover.cs:369-376`, `FloraDetail.cs:556-575`,
   `FloraMacalania.cs:1048-1062`, `FloraHeroes.cs:637-651`, `FloraUnderwater.cs:947`, `FloraVine.cs:781-790`,
   `FloraJointPlants.cs:377-383`, `FoliageGrass.cs:401-411` (all under `Runtime/Look/`). Unity keeps a draw that uses a
   block on its standard path, where block values apply (Unity 6000.3 manual, SRP Batcher), and the game already sets
   buffer-declared uniforms that way (`Runtime/ActorStoneLook.cs:506-509` for `ClassicSurface.hlsl:65`;
   `Runtime/Effects/ClothView.cs:269` for `_ClothBase`). So the move should not zero or pink anything, and SetPass
   cannot drop from it. Neither is shown by a picture: no shot was judged (the report's are after-only), and the brief's
   "SetPass before/after in one room" was not measured (follow-up 1).

6. **The buffer test had a gap (fixed).** It listed the moved names by hand and did not include the hero's six, so a
   loose `float _Rim;` planted in `FloraHero.shader` passed it (1/1, `.scratch/unity-EditMode.hnpXJujl.xml`). With the
   fix it fails ("Flora/Resources/FloraHero.shader: a Properties float redeclared beside the shared buffer",
   `.scratch/unity-EditMode.qEftWQkS.xml`). The shader was restored.

7. **OptionsPanel guard: small, correct, and no player is batch mode.** `ReadDisplayLayout`
   (`Runtime/UI/OptionsPanel.cs:1920-1924`) skips `Screen.GetDisplayLayout` in batch mode; its callers (`:140`,
   `:1928`, `:2147`, `:2164`) then see no monitors. `-batchmode` is passed only to the editor (`tools/unity.sh:1313`);
   `tools/headless-env.sh:7` is a comment, and `tools/sweep.py` (xvfb-run), `tools/xleft.sh` (a hidden tmc window) and
   `tools/release.sh` pass none. So no real run loses the Display page's monitor list. Not verified: that this stops the
   crash it was written for. After adding it the lane ran EditMode locally only (`REPORT.md:35`), and
   `Screen.mainWindowDisplayInfo` is still read in batch mode (`:1929`, `:1950`). B566 owns that.

8. **Census scope (a note, nothing to change).** The census takes the `MapSurfaces.Of` family plus Look scripts that
   load a shader with `Resources.Load<Shader>` and copy ClassicMap's properties, and it requires the UsePass text in
   each shader's source (`FloraLakeTests.cs:451-452`). `MapSurface` (far-plane layers, never on a battler) is not in
   it, as the report says.

9. **Not verified here:** that the SRP Batcher accepts the nine shaders at run time, and UsePass resolution inside a
   player. Both rest on the build log (passes compiled once, 0 shader errors); no frame debugger was run and this
   review ran no player, since it changed no shader.

## Gates (merged tree, da3966cfa, local Unity)

- `python3 -I tools/check-test-filter.py "Flora|Foliage|BattleTarget|Outline|SettingsChoice|AllocationWindowsRuleTests"`:
  ok, selects `FFXU.Tests.EditMode.FloraLakeTests` (22 tests).
- `tools/unity.sh check`: `FFXU compile ok`. The report's own check on its final tree ended in the wrapper's EXIT:1
  (a wrapper bug it names, `REPORT.md:15`), so this is the clean compile result on the final tree.
- `tools/unity.sh test EditMode "Flora|Foliage|BattleTarget|Outline|SettingsChoice|AllocationWindowsRuleTests"`:
  330 passed, 0 failed, 0 skipped (`.scratch/unity-EditMode.jzdKQTz0.xml`; before the merge
  `.scratch/unity-EditMode.41OoKyZE.xml`, same). The report's 233 was counted before its own ffxu-dev merge: the same
  filter then also selects 96 `SettingsChoiceGroupsTests` cases and one more `AutosaveChocoboTests` case, none of them
  this lane's (`.scratch/unity-EditMode.i5YmxksG.xml` against `jzdKQTz0.xml`).
- Jobs were started under their PID (`.scratch/flora-target-outline/review/start.sh`) and waited on by it (`wait.sh`);
  logs are in the same folder.

## Fixes by this review

- `11b1d2576` `FloraLakeTests.cs:345`: the moved names are read from the two flora lines of `ClassicSurface.hlsl`
  (count pinned at 15), so a float added there is guarded too; `:378` the census test's summary says what ships.
- `15998f467` `Runtime/Look/Foliage/README.md:230`: the README says what ships (battlers only, no draw change; blocks
  keep these draws off the batcher path).
- `da3966cfa` merge of ffxu-dev.

## Follow-ups

1. **One judged look at Remastered flora in the next build** (owner check, or one pair the lead judges): Kilika (bushes,
   vines, moss, path), a Macalania room (lake, crystal, heroes), an underwater room (kelp). The hourly sweep is
   Classic-only, so nothing automatic covers the picture of the float move; it is the one unverified visual risk here.
2. **BACKLOG B558 (d):** close as "no case today". If an outline ever shows through flora ground, the next step is
   drawing the map occluders through TargetMask. **BACKLOG B558 (c):** close as layout only. SetPass cannot change
   while every flora draw carries a MaterialPropertyBlock; to batch them, move the per-draw values into the instance
   buffer and drop the blocks.
3. **B566:** run the batch editor on the display-less host with the guard in, and look at
   `Screen.mainWindowDisplayInfo` (`OptionsPanel.cs:1929`, `:1950`), which it does not cover.
