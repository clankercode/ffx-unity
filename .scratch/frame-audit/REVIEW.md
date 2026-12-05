review frame-audit: land with follow-ups
ccb7cd8171f0b8f9bfd1c0233c4b5429356f39dc

Independent review of `lane/frame-audit` (brief `B71-frame-audit.md`, `REPORT.md` at `796d58dc`). `ffxu-dev` had not moved (`HEAD..ffxu-dev` empty). Added two review commits:

- `73c0a77b`: EditMode test for `BoneDriver` past-pose reuse (`StateView3D.cs`, `CharacterPoseTests.cs`).
- `ccb7cd81`: Fix `BenchTest.cs` Mono `gc_alloc_kb_per_frame` reporting (`-1` instead of fake `0.0` when Mono stubs `GC.GetAllocatedBytesForCurrentThread()` to 0), init `_decodedSeen` and reset `BenchProbe` at window start, replace obsolete `GameSettings.ForceClassic` with `Looks.LiveLook.Classic`, document `ProfilerRecorder.LastValue` lag, and fix the GC note in `docs/performance.md`.

## 1. Fix 1 exactness (`257f0e1a`, `StateView3D.cs` `BoneDriver.Tick`)

Condition: `bool reuse = blend && _decoded >= 0 && decoded == _decoded + 1 && ReferenceEquals(prev, _presentOf);`. Safe across every audited case:

- **Skipped decode (2+ updates in one frame at x2/x4, or missed Tick):** Safe. In `GameStateView.Refresh`, if native ran multiple updates (`pair.PreviousUpdate != old.Update`), `previous` is decoded into a fresh/spare `Snapshot` before `Release(old)`, so `prev` is a different `Actor` object and `ReferenceEquals(prev, _presentOf)` is false (even though `Decoded` increments by 1). If `BoneDriver.Tick` missed a decode (e.g., `decoded == _decoded + 2`), `decoded == _decoded + 1` is false, blocking reuse even if a spare `Snapshot` is later recycled.
- **Always-1x kept states and clock going back (B43):** Safe. `AlwaysAtOne` / `EffectDrawView.AtOne.cs` only buffers FXDR effect captures (`_atStates`) and does not touch `GameStateView`, `StateView3D`, or `BoneDriver`. Save loads trigger `Cut` (`prev == null`) or `pair.PreviousUpdate != old.Update` (new `Actor` instance).
- **Room change:** Safe. `GameStateView.IsCut` is true (`World.Map`/`World.Level` changes), so `Interpolates` returns false (`prev == null`, `blend == false`). Unseen actors are pooled (`Invalidate()` sets `_decoded = -1`), and `UpdateActors` is skipped while `MapLevel != s.World.Level`.
- **Battle start/end:** Safe. Map/camera cut sets `prev == null` (`blend == false`), and battle actors enter fresh or pooled (`_decoded = -1`).
- **Model swap / bone-count change (`blend` false on one side):** Safe. Model name change pools the old node (`Invalidate()`). Same-model bone-count mismatch makes `blend` false (`reuse` false); `Locals(a, _present)` is pure in `a` and `_bones`, so the next matching decode safely reuses `_present`.
- **Body overrides (R5 ragdolls `BodyOverride`, B17 character pose):** Safe. `_present` and `_past` are private to `BoneDriver`. `Direct` overrides still compute `Locals(a, _present)` from the game snapshot before returning; blended overrides (`mix`) interpolate into a local `Pose` without mutating `_present`/`_past`; `Rest()` only writes `Transform`s.
- **Live-look F7 rebuilds:** Safe. `Looks.LiveLook` does not touch `StateView3D` or `BoneDriver`.
- **Hidden/culled characters (B35 camera-cull):** Safe. When `!shown`, `UpdateActors` hits `continue` and skips `Tick`. Returning after >= 1 missed decode fails `decoded == _decoded + 1`. Unculling mid-decode (same `decoded == _decoded + 1`) still has the exact `a` from `_decoded` as `prev`.
- **Unwritten entries in `Locals` (`Solid == false`):** Safe. `Locals` unconditionally writes `into[i] = default` (`Solid == false`) for every `0 <= i < _bones.Length` and computes `_globals[parent]` in parent-before-child order, so swapping `_present` into `_past` is bit-identical to recomputing `Locals(prev, _past)`.

**Proof:**
- New EditMode test `BoneDriverReusesPastOnlyForSameActorOneDecodeLaterAndMatchesRecompute` tests all cases above and asserts exact transform parity against an invalidated reference `BoneDriver`.
- x1 sweep (`tools/xleft.sh sweep 7 15 27`): 3/3 PASS, 3 exact map/update matches.
- x2 battle picture check (`--devsave=7 --battle=8,0,4 --room-anim-battle-wait=6 --room-anim-speeds=2 --room-anim-fps=60 --room-anim-shots=90`, `--no-smooth-3d` off, x-boss headless): before vs after frame-to-frame mean RGB diff over 89 steps was 0.477 vs 0.485 median (p95 0.828 vs 0.813, max 5.241 vs 5.233) — zero snaps; 84 matched same-update frames had 1.270/255 median RGB diff (wall-clock alpha/waterfall phase). Also ran x4 `--selftest-game-frames` (`--frames-battle=8,0,4`, 2-7 updates/frame): 0 stepping characters/bones.

## 2. Fix 2 readers (`54f4821a`, `ClothView.cs`)

`MovingUpdates`, `TidusMovingUpdates`, `Shown.Moving`, and `Shown.MostMoved` are read **only** by `Runtime/SelfTests/EffectsTest.cs` (which activates on the exact same flags as `ClothView.MeasureMotion`: `--selftest-effects` / `--selftest-effects-battle`). `PoseSelfTest.cs` reads only `Characters`, `Segments`, `Weighted`, `Unmatched`, `Describe`, and `TraceActor` (all unchanged). No cloth wake-up/sleep rule, F12 overlay, or mod API reads motion distance. Rendered `_texels` are unchanged.
- `--selftest-effects --devsave=7` (x-boss headless): PASS with live non-zero counts (`104 moving (up to 0.0138)`, `73 update(s) with moving cloth, 73 on Tidus`).
- Minor non-blocking note: `ClothView.cs:221` still calls `view.Interpolates(f.Previous, a)` (computing two `FieldTransform`s) when `!measure` only to assign unused `beforeInverse`.

## 3. Bench audit (`BenchSamples.cs`, `BenchTest.cs`, `BenchProbe`, `docs/performance.md`)

- **Probes when off:** `BenchProbe.Begin`/`End` cost a single static bool branch when `On == false`, zero allocations, and no leftover probes exist in feature files.
- **Per-frame allocations:** Pre-allocated `BenchSeries` arrays and struct enumerators; `NoteSlow` allocates only on new top-8 frames.
- **Update vs between split:** Marks frames by `View.Decoded != _decodedSeen` at `EndOfFrame()`. Fixed `_decodedSeen` init at window start in `ccb7cd81` so frame 0 is not spuriously counted as an update frame (298-300 updates in 10 s).
- **Bugs fixed in `ccb7cd81`:** On Unity's release Mono player, `GC.GetAllocatedBytesForCurrentThread()` returns 0 even when `gc_gen0` is 1-9, so `gc_alloc_kb_per_frame` falsely reported `0.0` (and `docs/performance.md` claimed "No scene allocates: 0.0 KB of GC a frame everywhere. The GC/s is the game's own collections"). Fixed to report `-1` (unavailable) on Mono and corrected `docs/performance.md`.
- **Follow-up note on present wait:** `main_work` is timed on the same frame via `Stopwatch`, not the 4-frame-late counter. However, `_presentWait.LastValue` (`Gfx.WaitForPresentOnGfxThread`) lags by 1-2 frames in Unity's `ProfilerRecorder`, so occasional 24-40 ms single-frame present stalls remain in `main_work_minus_present_wait.max` and `slowest_frames[0]` (mean/p95/p99 are unaffected: ~0.11 ms steady-state wait). Verified empirically on x-left and documented in `BenchTest.cs`.
- **Doc spot-check:** Verified `docs/performance.md` against `.scratch/frame-audit/json/` for HEAD Classic Besaid (`254.8/257.0` fps, work `3.67/8.38/9.06`, render `0.69/1.10`, GPU `1.96/2.00`), HEAD Remastered kami01 (`211.6/213.0` fps, work `4.50/9.59/10.46`, render `0.69/1.41`, GPU `2.82/2.94`, 611 draws), and fix1/fix2 Classic kami01 (`4.16/8.74` -> `4.07/8.21` ms). All match.

## 4. Independent re-measure (x-left `--exclusive`, 1920x1080 fullscreen, Classic kami01 devsave 52)

Same `BenchTest.cs` (`defff547`) before (Fix 1 + Fix 2 reverted) vs after (both fixes), 2 runs each:

| run | fps | work mean/p95/p99 (ms) | update frames mean/p99 | render mean/p99 | GPU mean/p99 | GPU others / box CPU |
|---|---|---|---|---|---|---|
| BEFORE r1 | 219.9 | 4.41 / 9.62 / 10.83 | 9.65 / 12.04 | 0.54 / 0.92 | 1.25 / 1.30 | 2.2% / 27% (max 36%) |
| BEFORE r2 | 223.2 | 4.34 / 9.58 / 10.17 | 9.55 / 11.10 | 0.54 / 0.88 | 1.24 / 1.28 | 2.2% / 27% (max 35%) |
| AFTER r1 | 236.0 | 4.09 / 7.68 / 8.20 | 7.59 / 9.51 | 0.54 / 0.90 | 1.24 / 1.29 | 2.2% / 27% (max 33%) |
| AFTER r2 | 238.1 | 4.06 / 7.68 / 8.33 | 7.62 / 9.33 | 0.54 / 0.85 | 1.24 / 1.28 | 2.0% / 27% (max 35%) |

Mean across repeats: fps `221.6 -> 237.1` (+15.5 fps), work `4.38/9.60/10.50 -> 4.08/7.68/8.27 ms` (p99 **-2.23 ms**, update-frame mean `9.60 -> 7.61 ms`, between-frame mean unchanged `3.56 -> 3.57 ms`), render `0.54` and GPU `1.24` unchanged. Confirms the report's p99 drop (`10.12 -> 8.21 ms`).

## 5. BACKLOG follow-ups

All 7 follow-ups from `REPORT.md` and `docs/performance.md` are in `docs/lanes/BACKLOG.md` (IL2CPP under Dev tools; the 6 runtime items ranked 1-6 by measured gain under Remaster look) with owner files. Minor items observed but not separate BACKLOG entries: room-change async continuations (60-103 ms, mentioned alongside foliage set-up #4 without an owner file), Remastered `kami01` +409 draws vs Classic (GPU still 2.82 ms), and `ClothView.cs:221` extra `Interpolates` call when `!measure`.

## 6. Checks run

- `tools/unity.sh check` (at `ccb7cd81`): `FFXU compile ok`.
- `tools/unity.sh test` (at `ccb7cd81`, `.scratch/unity-EditMode.NrqZI3xO.xml`): 1277 total, 1270 passed, 0 failed, 7 skipped (including new `BoneDriverReusesPastOnlyForSameActorOneDecodeLaterAndMatchesRecompute`).
- `tools/xleft.sh sweep 7 15 27` (at `defff547`, runtime code identical to `ccb7cd81`): `3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: 6.912 / 9.352` (`7: 9.352`, `15: 6.912`, `27: 6.668`).
- `--selftest-effects --devsave=7` (x-boss headless): PASS (`104 moving (up to 0.0138)`, `73 update(s) with moving cloth, 73 on Tidus`).
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- Settings assets Unity re-saved during Linux64 builds (`DefaultVolumeProfile.asset`, `PC_RPAsset.asset`, `UniversalRenderPipelineGlobalSettings.asset`) were restored with `git checkout --`.
- Run folders cleaned on x-left (`588M`) and x-boss (`502M`).
