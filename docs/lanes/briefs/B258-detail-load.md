# B258 detail-load: high-detail mesh preparation off the main thread, and everywhere

Three follow-ups left by the B246 and B247 reviews, all on how high-detail meshes (hair, garments, smooth hands)
are prepared and applied. Each needs a cause, a fix for the class, a test that fails without the fix, and a measure
before and after (main-thread ms with sleeps and waits removed, GC bytes).

1. **Garment preparation on the main thread (B247 follow-up 1).** `ClassicLibrary.GetOrCreateGarment`
   (`Runtime/ClassicLibrary.cs:1033`, called at `:707` and from `ClassicLibrary.Hair.cs:256`) runs synchronously in
   `ApplyInstanceMeshes`. It costs 45.6 ms on the main thread for the whole party, and up to 14.5 ms cold for one
   model. Models with nothing to change (c005, c105-c107) still pay 1.3-5.7 ms.
   - Move the work into `PrepareInstanceMeshesAsync`'s worker, as smooth hands and hair already do. Read on the main
     thread only what Unity requires there.
   - Cache "nothing to change" per source mesh, so those models skip the pass.
   - The garment hang must look the same as before: run `ClothGarmentTests` and take one picture of Kimahri's
     loincloth and Yuna's skirt, walking on devsave 52.
2. **Prepared variants keep their full arrays (B246 follow-up b).** Prepared hair variants keep the surface data,
   the expanded blend shapes, UV2/4/5 and the first instance's `ClothView.Binding[]` for the whole session, up to 8
   per model. After upload, only the meshes and slots are needed. Drop the rest once uploaded, unless something later
   reads it; if so, say what reads it. Measure managed memory with the party loaded, before and after.
3. **Stages that never swap in detail meshes (B246 follow-up c).** `PartyPickerStage`, `LoadingView` and
   `SpoilsModelStage` never call `SyncDetailMeshes`. After a load wait times out, a model shown there stays plain
   for good.
   - Find every place that shows a `ClassicLibrary` instance (`rg 'Instantiate|ClassicLibrary' Runtime/`) and make
     the class safe. One shared helper that every stage calls is better than three copies.
   - Test: an instance whose hair job finishes after the stage opened gets its detail meshes.

Context (read-only): `/data/projects/ffx-unity/.scratch/landed/garment-pins/REVIEW.md` (B247) and
`/data/projects/ffx-unity/.scratch/landed/hair-cold-prep/REVIEW.md` (B246).

B257 `small-followups` is about to land. It edits `ClassicLibrary.Hair.cs` (`FailHairJob` retry, dead code
removed) and `PartyPickerStage.cs` (`ClassicModelBases` off the main thread). Merge `ffxu-dev` as soon as it moves,
and keep both sides.

## Checks

- `tools/unity.sh check`.
- `tools/unity.sh test EditMode "Cloth|Hair|ModelDetail|PartyPicker|Spoils|Loading"`, with
  `FFXU_HD_CENSUS_DIR` set the way `HairColdPrepTests` expects (see `docs/dev-tools.md`).
- Live, on x-left:
  - devsave 52, Remastered, high detail on: the party loads. Report the main-thread hair and garment work per frame
    at load (worst, p99) and managed memory, before (your base commit) and after.
  - devsave 109: the party picker shows high-detail hair and garments.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/detail-load tools/xleft.sh sweep 7 15 27` stays exact.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "IL2CPP-safe code", "test only what you touched", "frame time is
  work") and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/detail-load`.
  - Developer saves only. Never use `~/.config/unity3d/`.
  - `--exclusive` runs last at most 300 s and are windowed only.
  - Never touch windows on this machine's desktop.
  - Make sure the player you test is built from your head (`xleft.sh sync`).
- **Processes:** never use `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded.
- **Game data:** nothing derived from the game goes into git; pictures and logs stay in `.scratch/detail-load/`.
  The game folder, `upstream/` and ffx-rust are read-only. No GPL/LGPL code.
- **The machine:** one Unity job at a time. Check `free -g` first, and wait while it shows under 10 GB.
- **Commits:**
  - Restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`.
  - Then `git add`, `python3 -I tools/check-privacy.py`, commit, with no attribution.
  - Commit each working step.
- **Long jobs:** never sit waiting or end your turn to wait. Run them in the background, wait on their exact PID,
  and keep working.

## When done

1. Write `.scratch/detail-load/REPORT.md` (at most about 500 words):
   - line 1 is `ready <sha>` (or `blocked <sha>`);
   - for each item: the cause, the fix (file:line), the test and how it fails without the fix;
   - the measures before and after, and the checks, with numbers;
   - an owner-check line.
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes (`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`).
4. Stop.
