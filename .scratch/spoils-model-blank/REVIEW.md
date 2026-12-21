land with follow-ups
reviewed head 52213adb6

# B590 spoils-model-blank: review

The lane is safe to land: the loading arc is the brief's second half, the census is a fair guard, and nothing it
changes makes a tile worse. It does not fix the owner's fault, and its stated cause does not hold. The owner's
Devastator tile will most likely show the same small, turned claw again; the stage now logs what it framed, so the
next report says which side the fault is on.

Lane commits 172d602ee, 3ed62654c, e36399761. Review commits 0d1dd6457, f1358b369, e950071ad, 2f2bb76df. ffxu-dev
(e00edb65b, B585 wedding-train-floor) merged at 52213adb6; it touches no spoils file.

## Check 1: the cause argument

Not sound. Four points, each checked:

- **The skin flag was already on.** `ClassicLibrary.Asset.Instantiate` has made every skin with glTFast's
  `SkinUpdateWhenOffscreen = true` since the first world lane (7bc1b28d3). The lane's `updateWhenOffscreen = true`
  changes nothing for a real model, and its `--drops-3d-legacy` "before" pictures are the true state before the lane
  (they drew right on Vulkan and OpenGLCore). "Unity skins a SkinnedMeshRenderer only for a camera that sees it"
  describes a state the old code was never in.
- **The bind pose equals the bone pose in every real skinned model.** I skinned all 20 skinned models in the lane's
  import cache (w011, w031-w036, w051-w053, w055, w056, w061-w065, w080, w082, w083) with their joints and inverse
  bind matrices: posed bounds differ from rest bounds by less than 0.001 units. `BakeMesh` gives the same box the
  old code used, so that half changes no real model either.
- **Devastator is w061, not w064.** In the game's `w_name.bin`, record 0x03e, the Devastator row, gives Rikku model
  0x403d = w061, the model the survey lists as Claw. Record 0x002 gives 0x4040 = w064, Iron Grip, the weapon the
  owner's own log shows staged. The owner's picture has the shape of w061 in the lane's own tiles.
- **A skinning fault cannot make the owner's picture.** Skin matrices do not depend on the root or the pivot, and a
  weapon's joints do not move, so a stale skin is the same shape in the same place. Measured on the owner's
  screenshot: tile 143 x 142 px, the model 23 x 11 px, its centre at (-0.29, +0.68) of the tile, long axis
  horizontal. That is the whole claw at about 0.22 of its x-left size, turned about 90 degrees, up-left of the
  middle: drawn where it was not framed. (Read from pixels; I could not reproduce it.)

Both flags stay: `forceMatrixRecalculationPerRender` is Unity's documented switch for a skin drawn by hand, it costs
nothing at up to 6 skins, and it makes the stage independent of the library's setting. The deterministic route
(`BakeMesh` into a mesh drawn with `cmd.DrawMesh`) was not needed and would not explain the picture either.

Read and ruled out for "framed here, drawn there": per-slot camera globals, the room's screen-space clips (zeroed
during stage draws), the fader depth clip, `StageDetailSync`, `SkinMirrorCull`, and the ragdoll director's scans
(logging only). Not ruled out: anything true only of the owner's session (HD-model session, 11 mods, x2, Radeon on
radeonsi, the field map reloading under the results screen).

## Fixes, one commit each

- **0d1dd6457.** A cleared slot switched `updateWhenOffscreen` off on each skin it had held. The stage now notes each
  skin's own value and puts it back. Test
  `AClearedSlotGivesItsSkinItsOwnFlagsBack`, which fails with the old clear.
- **f1358b369.** The stage says in the log what it framed. One line per staged model (`ffx spoils 3D: wNNN staged:
  N part(s), S skinned; size (...), camera D`). The frame a slot is first drawn it measures the model about its pivot
  again, and if that moved it says so with both boxes. Nothing is re-framed. Test
  `AModelThatMovedAfterItWasStagedIsNamedOnceItIsDrawn`. One bounds pass per slot, once, on the main thread.
- **e950071ad.** The stage's comment and the two test headers no longer state the unshown cause; the tests' entry is
  w061.
- **2f2bb76df.** REPORT.md carries a corrections note (75 models, w061, the flag was already on).

## Checks 2 to 5

- **Cost.** `BakeMesh` runs only in `ComputeBounds`, at staging: once per compact model, twice for a long weapon or
  armour (again after the tilt or the pitch). Never per frame or per spin step. One scratch `Mesh`
  (`HideAndDontSave`), made on first use, kept while the screen is open, destroyed in `Release()`, which `Dispose`
  and quit both reach. The arc repaints its tile on each `Sync` while loading (one painter2D arc). `Tick` gains no
  per-frame allocation from the lane. Flags go back on slot clear, Release, Dispose and quit. An F7 look change
  neither restages nor clears a slot, so it needs nothing.
- **Loading state.** A `Failed` slot never shows the arc (import refused, load fault, instantiate fault or null, no
  drawable part): its tile is the old empty one. The arc can stay on while a load is genuinely pending or stuck, and
  on a slot that is ready but never drawn (`Tick` not called with the screen open, or every draw skipped). I added no
  time cap: it would bring the empty box back for slow imports, against the brief.
- **Tests.** By reading, not by running against the old stage: `ASkinnedWeaponIsFramedWhereItsBonesHoldIt` fails
  without the posed bounds (the staff sits 3 units off its bind pose, outside a camera framed on it);
  `ATileShowsItsLoadingStateUntilItsModelIsDrawn` fails without `Loading`. The first test asserts the flags it has
  just set and proves little; it stays as a tripwire. MinFill 0.35: the lowest real model is 0.39 (margin 0.04) and
  the owner's tile is about 0.16 by the same measure (margin 0.19). The census holds 75 models, not 78, and passes
  before and after, so it guards rather than shows the fix.
- **Classic look and EquipmentPreview.** Only `SpoilsModelStage.cs` changed under Runtime. The stage is the same in
  both looks and the lane's Classic run passed. `EquipmentPreview` changes only by the arc.

## Checks run

- `FFXU_UNITY_HOST=x-left tools/unity.sh check`: compile ok, before the merge and on 52213adb6.
- `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"`: ok, it selects both classes the branch added.
- `FFXU_UNITY_HOST=x-left tools/unity.sh test EditMode "<filter>"`, with filter
  `SpoilsModelStageSkinTests|SpoilsFramingCensusTests|Spoils3D|EquipmentPreview|SpoilModel|GearExchange`:
  before the merge and again on 52213adb6, total 99, passed 98, failed 0, inconclusive 0, skipped 1.
  `SpoilsModelStageSkinTests` passes 5 of 5. The one skip is the census: `tools/unity.sh` does
  not pass `FFXU_SPOILS_CENSUS_DIR` to x-left and the REPORT names no folder, so I did not run it. Its numbers above
  are the lane's two logs and my own read of the 20 skinned models.
- No live run: nothing I changed alters how a tile is drawn. x-left holds only the project mirror that
  `tools/unity.sh` keeps for this worktree.

## Follow-ups

1. **The owner's fault is open.** If the tile is still wrong, the next report's log says which side. A `moved after
   staging` line means something re-posed the instance after it was framed: then re-frame at first draw. Only a
   `staged` line with sane numbers (w061: 1 part, 1 skinned, long side about 4.5) and still a small claw means the
   draw side is at fault: the tile's UVs, the viewport, or the driver's skinning.
2. Reproduce under the owner's conditions rather than the survey's: a real battle from the Calm Lands field, x2, UI
   scale 85 %, HD models on, OpenGLCore, the owner's mods.
3. Let the census run on x-left: `tools/unity.sh` could forward `FFXU_SPOILS_CENSUS_DIR`.
4. Give the first skin test an assertion it does not set itself.
5. B589 (the same report) is the lane for Rikku's HD model.

Owner check: recheck Devastator (Rikku, Calm Lands) on the results screen, on OpenGLCore, and send the report from
that screen. The lines that start `ffx spoils 3D:` decide follow-up 1.
