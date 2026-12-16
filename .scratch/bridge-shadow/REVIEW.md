land with follow-ups — B474 bridge-shadow, head = this REVIEW commit on review fix 67f883a2b

# Review B474 bridge-shadow (Opus, high)

Merged ffxu-dev first (8add057db, clean, 101 commits). Reviewed `git diff ffxu-dev...HEAD`.

## Findings

1. **Fixed: the roofed rule didn't match the census (rooms under one ceiling cast indoors).**
   - The runtime room share counted only the kept parts (footprint ≤ PartMax 0.25).
   - So a room under one big ceiling part was never "roofed": the ceiling was dropped, and every beam or
     panel hung under it cast.
   - The lane's census (`after.py` on run3) counts every non-sky part. Its numbers ("68 roofed, 123 gain")
     described a rule the code did not run.
   - Live on the lane's head:
     - bvyt10 (Bevelle interior): 10,387 triangles cast at share 0.388.
     - djyt01 (Djose temple): 2,121 triangles at share 0.267.
     - dome01 (Zanarkand dome corridor): 476 triangles at share 0.323.
     - The census puts these rooms at 1.000 / 0.997 / 0.998.
   - 39 rooms the census calls roofed would have cast at runtime, e.g. bjyt05 21,138, cdsp07 13,824,
     bvyt10 11,535, bsil04, mcyt05.
   - Fix 67f883a2b: the room share counts every non-sky part's overhead cells, ceilings included. Sky parts
     still never roof a room.
   - The census totals now describe the code: re-derived from run3 = 382,936 → 253,231 uncast, 68 roofed,
     123 rooms gain casters.
   - Live after the fix:
     - Roofed, none cast: dome01 0.998, djyt01 0.997, bvyt10 1.000.
     - Unchanged and still casting: mihn05 (1,803 triangles, share 0.028), nagi05 (1,598), luca01 (1,856).
   - New tests:
     - `ABeamUnderOneBigCeilingDoesNotCast`: fails on the old rule, where the union is only the beam
       strip, about 5% of the floor.
     - `ASkyDomeDoesNotRoofTheRoom`.
2. **Indoor / canopy pictures (Remastered, devsave 7, x-boss hidden).** Old (`--shadows-no-overhead`) vs new;
   mean luma diff, pixels below the header:
   - dome01 (m316, dome interior):
     - The new picture was +4.1 brighter overall.
     - Darker by more than 12/255: 0.02% of pixels.
     - Nothing wrongly dark.
   - nagi05 (m56, Cavern of the Stolen Fayth): diff 0.00, darker 0.05%.
   - luca01 (m104, town square with banners and awnings):
     - Diff −0.14, darker 0.43%: banner and awning edges only.
     - Visually right.
   - Djose temple (m82), Kilika trials (m108), Bevelle (m195, m207): devsave 7 arrives under an event
     ("leader did not regain control"), so no picture. They are covered by the planner lines above. With the
     fix, all of them are roofed and cast nothing.
3. **Worker planning: OK.**
   - On the main thread: `FoliageMeshCopy` Take and Release, and the mesh builds (about 1 ms a frame).
   - On the worker: the plan reads only plain arrays, and `ClassicMapGameData`/`MapData.Parse`, already used
     on workers by MapView.
   - Stale results: a room change, shadows off or Classic calls `Clear()`. That cancels the job into
     `_abandoned`, whose copies are released once its task completes. `Finish` reads only the current
     `_job`.
   - A mod reload or a level reload hands over a new parts list, so a fresh plan starts.
   - Entry meshes are destroyed on Clear; no cross-room leak.
   - Nit: on application quit an in-flight abandoned job's copies are not released (DontSave meshes and
     process exit). Follow-up only.
4. **Classic: unchanged.**
   - `ShadowView.DisableShadows` calls `OverheadCasterView.Clear()`.
   - In `ShadowSettings.Material`, `shadowed` is false under `LiveLook.ClassicOnly`, so a cut surface gets no
     caster pass in Classic (test `ClassicGivesCutMapSurfacesNoCasterPass`).
5. **Cost.**
   - Lane's bench (x-left `--exclusive`): main +0.04 to +0.12 ms, GPU +0.01 ms.
   - Per-room plan on the worker: 25–126 ms. Main-thread take: 0.10–0.38 ms; 2.16 ms once on the first
     room of a run (bsil00).
   - The plan runs per room load, not per frame (it starts only on a new parts reference).
   - Draw allocates 0 B (`DrawingTheCastersEachFrameAllocatesNothing`, AllocationWindowsRuleTests green).
   - Shadow distance and cascades: untouched by the diff.
   - The fix only makes more rooms cast nothing, so the cost can only fall.
6. **Tests fail first.**
   - Spot-checked in the lane's `checks/failfirst.xml` against the old code: `ABridgeDeckOverThePathCasts`
     and `ACutMapSurfaceHasTheCasterPass…` fail ("a cut map surface casts (clipped by its cut)").
   - Both pass now.

## Checks (on 67f883a2b's tree)

- `tools/unity.sh check`: FFXU compile ok.
- `tools/unity.sh test EditMode "Shadow|RoomShadow|Caster|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`:
  127/127 passed, 0 failed, 0 skipped. Before the fix: 125/125.
- `unity.sh build linux64`: Succeeded (0 errors).
- Sweep `7 15 27` (x-left): 3/3 PASS, exact map/update, means 9.259 / 6.895 / 6.681, the same as the lane's run.

## Pictures

- `.scratch/bridge-shadow/review/pics/old/`, `pics/new/` (lane head): m316, m56, m104. Also
  `pics/diff-*.png`: grey = same, darker = new darker.
- `.scratch/bridge-shadow/review/pics/fixed/` (after the fix):
  - m116 (the owner's Oldroad bridge: the deck band with plank gaps is still on the path), m316, m56, m104.

## Follow-ups

1. bvyt10 / Bevelle, Djose, Kilika trials pictures are blocked: devsave 7 arrives under an event. A developer
   save that stands in those rooms is needed. (Lane's own follow-up.)
2. bsil00 (Besaid beach) now reads room share 1.000 ("roofed"). A few huge non-sky triangles take the
   whole-floor key. It cast nothing before either (13 overhead triangles), so it's harmless, but the
   whole-floor key could be limited to near-level triangles.
3. Abandoned plan copies are not released on quit (minor).
4. A plan cache per room: 25–126 ms of worker time on every room entry.
5. README line 57 is over 120 characters (predates the lane).

## Owner check (paste)

B474 bridge-shadow (Remastered, shadows on):
- The Highroad / Oldroad bridge (mihn05, map 116) should now throw a full deck shadow with plank gaps across
  the path under it, not just the struts.
- Indoor rooms (Bevelle, Djose temple, the Zanarkand dome corridor) must look as before, with no new dark
  bands from ceiling beams.
- Town squares with awnings (Luca) and caves (Cavern of the Stolen Fayth) gain at most small shadows under
  overhangs.
- Classic must be unchanged.
