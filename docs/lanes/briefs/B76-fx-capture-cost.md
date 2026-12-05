# Lane B76 `fx-capture-cost`: the effects capture off the update frame's critical path

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test boxes through `tools/xleft.sh`, commit messages without attribution lines). An Opus lane, high.

## Why

FFXU must hold its frame rate (REQUIREMENTS: above 100 fps everywhere; 160 fps Classic on the owner's machine) and
the 1% low is the miss. B71 `frame-audit` (landed 8fa8f738; `docs/performance.md`, "Unity's frame at HEAD (lane
B71)") showed every scene is bound by the main thread, and the frames that take a game update carry 7.5-9 ms of work
against about 3 ms for the frames between. The largest single share left is **the effects capture**, about 2 ms of
each update frame in effect-heavy rooms (Classic Besaid p99 1.98 ms, Remastered Besaid p99 2.25 ms; build p99
1.4-1.7, blended upload 0.8-0.9, read 0.5). Follow-up 1 in that section and in `docs/lanes/BACKLOG.md` ("Frame-audit
follow-ups").

## What to do

1. **Measure first, on the frames that matter.** Use B71's bench (`--bench`, `BenchProbe` spans; read
   `docs/performance.md` for the method) on Classic Besaid (developer save 7), Remastered Besaid, and a battle with
   effects (save 7 `--battle=8,0,4`, Swordplay or a spell). Split `EffectDrawView.Tick` into read
   (`ReadCapture`/`Capture.Decode`/`ApplyTopologies`), owners, `Build` (with `AppendPrimitives`, `MaterialFor`),
   `Sanitise`, `Upload`/`UploadBlended` (with `_blend.Starts`). Report main-thread work (not the gap between frames),
   mean, p95 and p99, update frames apart from the frames between.
2. **Cut it.** Candidates, by the audit's estimate; take the ones the numbers back:
   - one pass over the vertices: fold `Sanitise` into the decode or the build loop;
   - decode the capture and build the index list on a worker (a C# job or a `Task` on a pooled buffer; the native
     reads are already copies into managed arrays), so the main thread only picks materials and uploads; keep the
     result for the update it was asked for, and fall back to the main thread when the worker is late;
   - upload through `Mesh.SetVertexBufferData` with one interleaved struct and `MeshUpdateFlags` that skip
     validation and bounds, instead of five channel uploads plus the colour-start copy loop;
   - skip the upload when the capture's bytes equal the last one's (rooms whose effects hold still).
   Keep the picture exactly the same: the effect draws, their order, the blend between updates above ×1 (B27), the
   always-1x path (B43, `EffectDrawView.AtOne.cs`), the Remastered replacements (R1, owners), underwater (R8), F7
   live look (B67/B75) and the frame-buffer copies.
3. **Say what's left** with numbers, and what the next cut would be.

## Checks

- `tools/unity.sh check`, `tools/unity.sh test` (0 failed; EditMode tests for any new decode/build split: the
  worker's output equals the main-thread path's for a recorded capture, byte for byte), `python3 -I tools/check-privacy.py`.
- The sweep `tools/xleft.sh sweep 7 15 27` exact; `--selftest-effects --devsave=7` PASS; a ×2 and ×4 battle with
  effects (B71's review shows how: `.scratch/landed/frame-audit/REVIEW.md`) shows no snap or missing draw.
- Before/after on x-left `--exclusive` (at most 300 s each, two runs each): Classic Besaid, Remastered Besaid and the
  battle; fps, main-thread work mean/p95/p99, update frames mean/p99, render thread and GPU. Done when the effects
  capture's share of an update frame is at most half of today's in those three scenes, with the picture unchanged.

## Files you own

`Runtime/Effects/EffectDrawView.cs` (the `Frame` capture and its `Decode`), `EffectDrawView.Rendering.cs`,
`EffectBlend.cs` and new files beside them; bench probes in `Runtime/Debug/BenchSamples.cs` (`BenchProbe`) and
`Runtime/SelfTests/BenchTest.cs` (B71's code: add, don't rename).
Not `EffectDrawView.AtOne.cs` beyond what a shared buffer needs, not the native plug-in (if a native change would
help, name it in the report).

Other lanes now: B75 look-switch (`Runtime/Look/LiveLook/`, OnLook warm-ups, OptionsPanel Game rows), B11 viewport
(`Ui.cs`, `StateView3D` projection), B70 click-to-move under review (`GameInput.cs`, native pad), B73 atel-breaks
under review (native watch, Atel view), C1 shadow-harness, R10 falling-water (waiting for the owner). Merge
`ffxu-dev` before you start and before you say ready.

## When done

Write `.scratch/fx-capture-cost/REPORT.md` in the worktree: the split before/after (per step, mean/p95/p99), what you
changed and why, the before/after table, what's left, the checks with their numbers. Commit on `lane/fx-capture-cost`
(REPORT.md with `git add -f`; `.scratch` is ignored).
