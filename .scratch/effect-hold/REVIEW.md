land with follow-ups
reviewed head d4abc2db8

# B261 effect-hold: review (Opus, high)

The implementer's head is d607d4852, reported ready in REPORT.md (be97c6e1d). I merged ffxu-dev twice, with no
conflicts either time:

- **baab95ac8.** The live runs and the sweep ran on this head.
- **d4abc2db8, the reviewed head.** This merge brought in only B260's PartyPicker UI and docs: no effect file and no
  player-relevant change. On it I re-ran `unity.sh check` and the filtered tests (+ PartyPicker).

The review made no code changes. Its only commits are the merges and this file.

## Findings

### 1. The shared hold

- **Stamped once per capture.** `TickCapture` runs `Revision++` and then `ApplyGrowthHold()` before `AtOneTake` and
  `_blend.Begin`. `_growthAppliedRevision`/`_growthAppliedUpdate` guard it, so the hold applies exactly once per
  capture. `GrowthHold.Apply(Frame)` (Begin, then Visible per draw, then End) stamps `Draw.HeldVertices`.
  `VisibleVertices` is `max(0, Vertices - HeldVertices)` while held, and `Vertices` otherwise.
- **`Vertices` against `VisibleVertices`.** I grepped every `.Vertices` in the touched files and their callers.
  - The drawing paths read `VisibleVertices`: Build/AppendPrimitives, ViewShare, AtOne AppendBlend fade and
    AtOneDraw, FallingWaterShapes, FireScreenProbe, PyreflyCardTracker and Ui2dOverlayPass.
  - Whole `Vertices` remains only where it should: EffectBlend pairing, index ranges, CopyDraw, and the census line.
  - The census line now also prints `held=`.
- **Rebuilds.** A rebuild of the same capture (look change, F7) skips Apply, because the revision guard sees the
  capture already stamped. It reuses the stamped `HeldVertices`, so it holds the same draws. `_blend.WithholdHeld`
  runs again on every Build. It is idempotent: it sets held slots to `NeverBlend` and their flags to 0.
- **Pause, skip and room change.** These reach the hold only through `MostApart`=4 updates: a draw grown since an
  update more than 4 apart is not held. A room change resets the hold through `ResetGrowthHold`. Paused frames never
  bump `Revision`, so they never re-apply the hold.
- **AtOne.** `AtOneTakeAt` applies the hold if this capture is not stamped yet. Only then does it run CopyDraw, which
  copies `HeldVertices`, and `GrowthHold.WithholdHeld(_atLatest.Draws, _atLatest.Positions)`. A kept frame therefore
  carries the stamp of the capture it was taken from, not a later capture's. The mutation test below shows this is
  load-bearing.
- **`--fx-verify`.** `VerifyPrimitives` now passes the same `checkUv` (look.Textured) that Build passes, and both
  sides read the same visible vertices. It compares like with like. The live result is under Checks.

### 2. The UV rule

- **Shader.** `UvSet` (|UV| < `UvLimit` 64) now applies only when `Look.Textured`, which is
  `(flags & 8) || video || framebuffer`. ClassicEffect.shader samples UVs only under `FFX_TEXTURE`, and that keyword
  is on only when `l.Textured && name.Length != 0`. Ui2dOverlayPass uses the same rule (`state.Textured`).
- **No other UV readers.** FallingWaterShapes (Sound and Phase use `UvSet`) and FireScreenProbe use
  `ValidVertex(frame, v, look.Textured)`. Replacements take the visible draw and do not read the UV of an untextured
  draw. I found no path that reads an untextured draw's UV.
- **Positive side effect.** The B248 rule now on ffxu-dev drops untextured draws that carry large, unused UVs: halos,
  rain and lightning. This lane restores them. Record this in BACKLOG as a fix to B248.
- **Census.** `uv_census.json` has 15 room rows and 3,850 captures. REPORT.md claims 21 scenes and 6,200 captures; the
  difference is presumably the "deep pass", which was not saved. The totals for untextured draws with |UV| ≥ 64 match
  the report. No textured vertex reaches 64; the largest textured bucket is 1..4, which fits the reported max of
  2.991. The conclusion holds, but the saved evidence covers fewer scenes than claimed (follow-up b).

### 3. Tests

All four new tests in `FxCaptureCostTests.cs` drive the real `EffectDrawView`, `EffectBlend` and `GrowthHold` code
through the test hooks (`AtOneTakeForTest`, `AtOneDrawAtForTest`, `AtOneMeshForTest`, `AtOneMixForTest`), not copies.
I ran two mutations, each restored from a backup afterwards; git diff is clean:

| Mutation | Test run | Result |
| --- | --- | --- |
| Removed `GrowthHold.WithholdHeld(_atLatest.Draws, _atLatest.Positions)` from `AtOneTakeAt` | `AlwaysAtOneHeldSlotsAreNotBlendedFromOnNextState` | **Failed**, as it should |
| | `AlwaysAtOneGrowingDrawHoldsNewVerticesOneUpdate` | Passed (it checks the drawn count, not blending) |
| `ValidVertex` ignores `checkUv` (B248 rule restored) | `UntexturedDrawsKeepLargeUnusedUvsWhileTexturedDrawsDropStaleUvs` | **Failed**, as it should |
| | `SharedGrowthHoldAppliesToFallingWaterAndUi2dPaths` | Passed (it doesn't depend on UVs) |

### 4. Cost

I compared `bench-before-kami00.json` and `bench-after-kami00.json`:

| Measure | Before | After |
| --- | --- | --- |
| GC gen0/1/2 | 0/0/0 | 0/0/0 |
| `gc_alloc_kb_per_frame` | 1.08 | 0.63 |
| Main work minus present wait, mean/p99 (ms) | 3.38/6.64 | 3.51/6.17 |

- The steady state allocates nothing new. Apply, Visible and WithholdHeld reuse fixed arrays, and the stamp is one
  int per Draw.
- REPORT.md's fx.build-all figures (0.557/0.801 → 0.541/0.722 ms) are not in the JSONs, which have no per-probe rows.
  The "after" run also had 8.2% other GPU use, so it was contended.
- By reading the code, the added work is one pass over the draws per capture. It is flat within noise (follow-up c).

## Checks

All on baab95ac8:

| Check | Result |
| --- | --- |
| `tools/unity.sh check` | `FFXU compile ok` (15 projects) |
| `tools/unity.sh test EditMode "FxCaptureCost\|GameFrames\|AlwaysAtOne\|EffectMeshUpload\|EffectReplacement\|EffectsWire\|FallingWater\|Underwater\|FireScreen"` | 237: 233 passed, 0 failed, 4 skipped |
| Mutations | 2/2 caught (above) |
| `xleft.sh sweep 7 15 27`, x-left player synced from baab95ac8 | 3/3 PASS, 3 exact map/update matches, median/worst 6.893/9.182 |
| `unity.sh check` + the same filter `\|PartyPicker` on d4abc2db8 | compile ok; 276: 272 passed, 0 failed, 4 skipped |
| Live devsave 51 kami00, ×1/×2, `--fx-verify`, x-left headless | **PASS** (detail below) |
| Live devsave 7 `--battle=8,0,4 --falling-water=classic`, Garuda, ×1/×2, x-left headless | **PASS** (detail below) |

Live kami00 (devsave 51, ×1/×2):

- `--fx-verify`: 0 mismatches in 120 captures at ×1 and 240 at ×2.
- At ×1: 110 of 110 captures drawn. At ×2: 139 of 139 drawn.
- 0 cuts, and 0% of effect texture frames skipped.
- log-scan: 0 errors.
- I looked at the ×1 and ×2 frames: fog, the save sphere and Tidus are all whole, with no bars and no missing parts.

Live Garuda (devsave 7, `--battle=8,0,4 --falling-water=classic`):

- At ×1: always-1x effects drawn in 269 frames at 29.9 source ticks/s.
- At ×2: drawn in 256 frames at 30.0 source ticks/s.
- 0 refused mesh uploads.
- I looked at the ×2 frame: the battle and the effects are whole.

A Garuda run without `--falling-water=classic` (the default, Remastered falls) passes too. Its ×2 phase reports
always-1x effects drawn in 0 frames, and I reproduced that twice. The cause is not this lane:

- At ×2, `FallTaken` gives bsil05's waterfall draws, which are all on the always-1x list, to the Remastered
  falling-water replacement.
- The always-1x list is then empty, so the counter has nothing to count.
- The ×1 phase is unaffected (258-265 frames).

The lane's own three runs all used `--falling-water=classic` and drew in 243-308 frames at ×2. The B43 review used the
same command.

The live runs were first started on x-boss. They sat for 8 minutes queued behind `~/.ffxu-mp-hold.lock`, which an
old shadow-entrance wrapper (PID 1059520, ssh client gone, stuck in pipe_write since 15:52) still held. I stopped
only my own PIDs and reran both runs on x-left. I left the shadow-entrance process alone for the lead.

## Follow-ups

- (a) Measurement readers still use whole `d.Vertices`:
  - FireDetector, around lines 317-642, 826 and 916;
  - WeaponFireTracker, 207, 614 and 667;
  - ScreenFadeView, 41-94;
  - FallingWaterPlace:86, FieldPyreflies:119 and FireRuntime:1135.

  They only measure or detect and draw nothing, so a held tail can at most shift one update's estimate. They should
  move to `VisibleVertices` for consistency.
- (b) Save the full 21-scene census (including the deep pass), or correct REPORT.md to the 15 rooms and 3,850
  captures that `uv_census.json` actually holds.
- (c) Re-bench fx.build-all on kami00 with `--exclusive` and per-probe rows saved. The reported 0.557 → 0.541 ms has
  no saved evidence and comes from a contended run.
- (d) x-boss: shadow-entrance's stuck wrapper PID 1059520 holds `~/.ffxu-mp-hold.lock` exclusively. It took the lock
  in alone mode while ffx-multiplayer's 15:07 HOLDS was open. Its ssh client is gone and it is blocked writing to
  stdout, so the lock stays held after the 15:58 RELEASED. Every x-boss FFXU player waits behind it in `flock -s 7`;
  at 16:06 there were 9. That lane or the lead should stop it. xleft.sh could also take the lock with a timeout.
- (e) RoomAnimTest: the "always-1x effects drawn" counter reads 0 when the Remastered falls take the listed draws. It
  should say so ("taken by falling-water"), or the check should count those draws, so the run doesn't read like a
  regression. Garuda checks should keep using `--falling-water=classic`.
