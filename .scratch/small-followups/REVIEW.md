land with follow-ups
reviewed head cacbec364 (fixes at f364bb53d)

# B257 small-followups: review (Opus, medium)

Implementer head `cacbec364` (agy Gemini 4 Neon). Merged `ffxu-dev` (`b082a49b9`) first.

## Findings

1. **args_os (native): right.** `rg 'env::args\('` over `native/` finds nothing. Every reader uses `args_os()`.
   - `trace_arg_present`: same exact-match rule as before.
   - `parse_albhed_test_override`: same prefixes, same last-wins rule for mask and switch, and still only active with
     `--selftest-albhed`; non-UTF-8 arguments are skipped.
   - `ffx-import`: `--game-dir` and `--out` take raw paths; the last one wins, as before. Other arguments must be UTF-8;
     a bad one prints `argument is not valid UTF-8: …` and exits 1 instead of panicking. Valid input behaves as before.
   - All three tests use non-UTF-8 `OsString`s, and the old `args()` would panic on them.
2. **DrawnBound: two faults, fixed.**
   - *Overlapping HUDs:* `_boundOwner` is right. Disposing an older HUD after a newer one has drawn leaves the newer
     HUD's bound, and the test covers this.
   - *Cover:* clearing the bound on `Cover(true)` was right, but it had two holes:
     - On `Cover(false)` nothing republished the bound until the next decoded game update re-rendered the bar
       (`Ui.cs`: `_hud.Render` runs only on a new update; `Cover` runs every frame). With the game held, or at
       ×0.5, mod windows could lie over the visible bar for one or more frames.
     - A `Render` while covered published the bar's off-screen bound (100000 px left).
     - Fix: the bar keeps its last on-screen bound, does not publish while covered, and republishes on the uncover.
       `BattleHudView.Cover` calls `BattleCameraBar.Cover`. The test now covers a render while covered and the uncover.
3. **ClassicModelBases off the main thread: right, with one fault fixed.**
   - *Thread safety:* the native read is `classic().model_bases` → `lock(&self.open).clone()` → `Importer::read`.
     It is the same path as `motion_clip`, which `ReserveIdle` already reads on `FrameWorkers`. The C# wrapper is
     static; its only shared field is a write-once `_modelBasesMissing` flag.
   - *Cache:* keyed per model name (ordinal), capped at 256 entries (cleared when full), and in-flight reads are
     shared.
   - *Fault 1:* an empty result (archive closed, read failed, or an exception) was cached for the session.
   - *Fault 2:* a worker from an older generation (after a test reset) removed the newer in-flight entry for the same
     model.
   - Fix: empty results are not cached (the next stage asks again), and a stale generation touches nothing. New
     test: `AFailedModelBasesReadIsNotCached`.
   - *Main thread:* `Advance` never blocks. It checks `IsCompleted` and staging waits a frame.
   - *Close or dispose race:* none. The task is static and holds no stage. A finished read only fills the cache.
     `ReleaseGear` clears `BasesLoad`/`Bases`, and a piece that is released and asked for again starts a new
     `LoadModelBasesAsync`, which hits the cache.
   - *After-measure* (lane, devsave 109, x-left `--exclusive`, `cacbec364`):
     - main-thread gear-bases reads: 14 calls / 2.03 ms / 27,520 B → 0;
     - first open: mean 13.86 → 13.53 ms, worst 35.34 → 36.17 ms (noise), GC 93,056 → 51,248 B.
     - Review re-measure at `f364bb53d`: see Checks.
4. **Hair retry: right.**
   - *No loop:* the failure count per variant reaches `HairMaxFailures = 2`, then the variant is cached plain, and
     `AskHair` returns early for a cached variant. A success clears the count, and `DisposeHair` clears all counts.
   - *Logs once:* only on failure 1. The test checks one warning over both failures.
   - *No leak:* `DropHairJob` destroys the writer mesh and the job's meshes and cancels the worker. A cancelled job's
     late exception is ignored (`if (!job.Cancelled)`).
   - *Thread safety:* `_hairFailures` is used only on the main thread (`FailHairJob` runs after the `await`, on the
     Unity sync context, beside `_hairPrepared`).
   - *`HairJob.Token` removed:* the worker now takes `_assetCancel.Token`, which is the same token the job used to
     copy. No behaviour change.
   - *Removed names:* `rg` over `Assets/`, `tools/` and `docs/` finds no other users. `ShapesMs`, `MaterialsMs` and
     `SlowRead*`/`SlowWrite*` remain only as `HairJob` fields, which the job's own log line reads, not
     `HairPrepared`'s. Kept, as listed in the report: `CaptureMs`, `UploadMs`, `SolveMs`, `BuildMs`,
     `LastHairPrepared`, `HairJobsAsked`/`HairJobsStarted` (read by `HairColdPrepTests`).
5. **Docs: right.** `docs/dev-tools.md`, `MsgSkipTest.cs` and `Runtime/UI/README.md` match the hook-census review:
   devsave 27, `--msg-skip-warp=77,0` (lchb18), worker 12, `--msg-skip-double-ms=50`, and the 606 ms hold. Without
   the warp the run lands on map 123 and fails.

## Fixes

- `f364bb53d`: two fixes, each with a test.
  - Camera bar: keeps its last on-screen bound, publishes nothing while covered, and republishes on the uncover.
    `BattleHudView.Cover` calls `BattleCameraBar.Cover`.
  - `LoadModelBasesAsync`: empty or failed reads are not cached, and a stale generation touches nothing.
  - Tests: `DisposingTheBattleHudResetsTheCameraBarDrawnBound` gains the covered-draw and uncover assertions; new
    `AFailedModelBasesReadIsNotCached`.
  - Both new assertions contradict the old code paths. I did not run a separate revert to show the failure.
- Merged `ffxu-dev` (`b082a49b9`, brief B258 only), with no conflicts.

## Checks

All on `f364bb53d`, logs in `.scratch/small-followups/review/`.
- `tools/native.sh clippy`: 0 warnings. `build linux` and `install-unity linux`: OK. `tools/native.sh test`: 639 passed,
  0 failed, 4 ignored (includes `msg_skip`, `message_text`, and `parse_cli_args` in `ffx-import`).
- `tools/unity.sh check`: OK.
- `tools/unity.sh test EditMode 'BattleCamerasTests|PartyPickerTests|HairColdPrepTests|ClothListTests'`:
  - without `FFXU_HD_CENSUS_DIR`: 78 passed, 0 failed, 9 skipped;
  - with `FFXU_HD_CENSUS_DIR` (an import-cache `chr` folder, c001-c007 and c101-c107): 87/87 passed, including both
    hair retry tests.
- Player build `linux64`: OK. `xleft.sh sync`, then `check`: the box player was synced from `f364bb53d`.
- `FFXU_XLEFT_DIR=…/small-followups-review tools/xleft.sh sweep 7 15 27`: 3/3 PASS, 3 exact map/update matches; mean
  RGB 9.227 / 6.921 / 6.683 (lane: 9.434 / 6.918 / 6.683).
- Party picker first open (devsave 109, x-left `--exclusive`, windowed, `f364bb53d`): PASS. Worst main-thread work
  25.37 ms, mean 10.73 ms over 18 frames; GC 50,864 B; the picker's own work 2.58 ms at most in a frame.
  - Lane's before: mean 13.86 ms, GC 93,056 B. Lane's after: mean 13.53 ms, GC 51,248 B.
  - GC matches the lane's after. Frame-time differences between runs are box noise (GPU others 0.6 % this run).
  - The lane's "gear bases on main thread" counter was a temporary probe in its before build and is not in the
    tree. `StageGear` now only reads `g.Bases`, so it does no archive read.
- Run folders `small-followups-review` and `small-followups` are cleaned on x-left and x-boss.

## Follow-ups

- `MaxCachedBases` clears the whole cache when full. That is fine at 256 gear models; an LRU would only matter if the
  cache ever covered more.
- `ffx-import` still rejects a non-UTF-8 subcommand or argument (with an error, not a panic). That is enough for a
  dev CLI.
