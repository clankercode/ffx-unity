ready 7d4d093e5

Merged `ffxu-dev` (B257) at `7d4d093e5`. Stayed in C# (direct Unity `Mesh`/`SkinnedMeshRenderer` APIs; `docs/dev-tools.md` updated).

## Items

1. **Garment worker & no-change cache (B247 #1).**
   - *Cause:* Non-hair models (`c008`, cloth NPCs) still called `GetOrCreateGarment` synchronously in `ApplyBaseMeshes`; neither path cached no-op meshes (`c005`, `c105`–`c107`).
   - *Fix:* Added renderer-free `GarmentSkin.SurfaceBinding`, minimal `MeshArrays.Capture`, worker-safe `Hang` (`Effects/GarmentSkin.cs:99-250`); moved `HairSource.Garment` to `SurfaceBinding[]` (`Look/Hair/HairSource.cs:116-121`); added `EnsureGarmentAsync`/`RunGarmentWorkerAsync` and `_garmentNoChange` per `(Mesh, Swapped)` (`ClassicLibrary.cs:647,1050-1160`, `ClassicLibrary.Hair.cs:287,722,945`).
   - *Tests:* `ClothGarmentTests.NonHairModelGarmentRunsOffTheMainThreadAndMatchesSync` (without worker: `c008 garment hang must not solve on the main thread`); `NothingToChangeModelsCacheNoOpAndSkipSubsequentPasses` (without cache: `c005: cached no-change source mesh must skip garment pass on second variant`; `c005` 2nd-variant solve `13.1->2.4 ms`, capture `0.553->0.127 ms`).

2. **Drop post-upload arrays on `HairPrepared` (B246 b).**
   - *Cause:* `HairPrepared` kept `HairSource` (and first instance's `ClothView.Binding[]`), `PartPlan[]` (UV2/4/5), and `SubdividedMeshData` (vertices/normals/expanded blend shapes).
   - *Fix:* Replaced surface arrays with `PreparedSurface(Part, Slots, Acquired)` and trimmed `HairPrepared` (`ClassicLibrary.Hair.cs:73-125,951-962`), clearing `job.Data` post-upload. Retained only `Variant`, `Base`, `Meshes`, `HairSubmeshes`, `PrimaryInfo`, `Surfaces`, `Owned`, `Primary`, `Serial`, `Uses` (read by `ApplyPrepared`, `AttachHairSurfaces`, `CacheHairPrepared`, `DisposeHair`).
   - *Test:* `HairColdPrepTests.PreparedVariantDropsArraysAndFirstInstanceBindingsAfterUpload` (retaining `HairSource`: `HairPrepared still retains post-upload heavy data: HairPrepared.LeakedSource (HairSource)`).

3. **Stage detail sync (B246 c).**
   - *Cause:* Only `StateView3D` synced pending detail meshes; other `ClassicLibrary.Instance` viewers stayed plain after timeouts.
   - *Fix:* Audited all viewers; added zero-alloc `StageDetailSync` (`StageDetailSync.cs:20-64`), wired into `PartyPickerStage.cs:565,1184-1204`, `LoadingView.cs:189,294`, `SpoilsModelStage.cs:240`, `EnemyModelPreview.cs:160`, `StateView3D.cs:1327`.
   - *Test:* `HairColdPrepTests.StagesSwapInDetailMeshesWhenHairJobFinishesAfterOpen` (no-op sync: `PartyPickerStage: Tick swapped in prepared hair`).

## Measures & checks (`fd13e06bb` -> `7d4d093e5`)

- **x-left `--exclusive` devsave 52 Remastered HD (`look-switch-mesh`, `base-52-lsm.log` vs `after-52-lsm.log`):**
  - Base (`GPU during the run: others 1.7% avg, 8.5% max; 800-800 / 100-875 MHz; CPU 22% avg, 34% max`): PASS (`badSkin=0 badCloth=0`); load 48 frames worst/p99 `2.887 ms`, overall worst `4.227 ms` (f748, work `81.643 ms`, gc `0 B`); play heap `87–137 MB` (`87/193`), F7 `91–135 MB` (`104/179`).
  - After (`GPU during the run: others 0.6% avg, 1.1% max; 800-800 / 100-875 MHz; CPU 19% avg, 27% max`): PASS (`badSkin=0 badCloth=0`); load 41 frames worst/p99 `3.778 ms` (f354, work `12.743 ms`, gc `0 B`, main-thread garment `0.000 ms`); play heap `76–132 MB` (`76/196`, **-11 MB**), F7 `79–118 MB` (`88/151`, **-16 MB used, -28 MB reserved**).
- **x-left `--exclusive` devsave 52 (`selftest-hair-cost=4`, `base-52-hd.log` vs `after-52-hd.log`):**
  - Base (`others 0.6% avg, 1.3% max; 800-800 / 100-875 MHz; CPU 29% avg, 33% max`): load worst/p99 `3.669 ms`; play heap `84–122 MB` (`104/167`).
  - After (`others 0.6% avg, 1.2% max; 800-800 / 100-875 MHz; CPU 28% avg, 37% max`): load worst/p99 `6.033 ms` (f412 Boehm GC inside `Object.Instantiate`, garment `0.000 ms`); play heap `72–122 MB` (`87/160`, **-17 MB**).
- **Visuals:** `shots/kimahri-walk.png`, `shots/yuna-walk.png` (devsave 52 walking, pins off skin `0.00`, clean hang); `picker-109.log` (exit 0, 0 errors), `shots/picker-109/01-status-select-remastered-a.png` (all 7 members show high-detail hair & garments).
- **Checks:** `unity.sh check` ok (15 projects, 0 errors); EditMode `"Cloth|Hair|ModelDetail|PartyPicker|Spoils|Loading"` (`FFXU_HD_CENSUS_DIR`) **329/329 passed**; `check-privacy.py` clean; `xleft.sh sweep 7 15 27` **3/3 PASS, 3 exact matches** (RGB diff `9.185 / 6.920 / 6.683`, median `6.920`).
- **Kept in `.scratch/detail-load/`:** cited logs (`base/after-52-lsm`, `base/after-52-hd`, `picker-109`, `walk-kimahri`, `walk-yuna`), 3 cited PNGs, `PROMPT.md`, `REPORT.md`.

**Owner check:** Load devsave 52 in Remastered HD (walk Kimahri/Yuna to check loincloth and skirt) and open Triangle › Status on devsave 109 (all 7 members show high-detail hair and garments).
