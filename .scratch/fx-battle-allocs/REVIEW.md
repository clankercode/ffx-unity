land with follow-ups
reviewed head ce698e3d6

# B312 fx-battle-allocs review (Opus, medium effort)

Implementation reviewed: `ffxu-dev...14a26c5d4` (agy Gemini 4 Neon), plus the report at 01c1a7255. Review fixes:
159649d7c and f7f2664ff. ffxu-dev (21fb69fce) is merged in at ce698e3d6. Every live check below ran on a player built
at ce698e3d6, with the native plug-in rebuilt and installed for the merge.

## 1. Same picture

- **Lazy CPU `EffectBlend.Positions`/`Colours`: safe.** No runtime code reads them. I grepped `Runtime/`, Lua,
  the dev panels and the reflection paths. The only callers of `EffectBlend.Blend()` are EditMode tests, and every test
  calls `Blend()` before it reads these arrays. What the GPU path, fx-verify and `DrawnPositions` read is
  `StartPositions`/`StartColours` and `Capture`, and those are still filled every capture. Live fx-verify (below)
  compares them bit for bit.
- **`SortFloats`: correct.**
  - NaN never reaches either caller. `ScrollOf` keeps only `UvSet` pairs, whose range test rejects NaN.
    `BodySampler` skips NaN/Inf points before computing distances.
  - Length 0 and 1 return early. Equal values come out identical, so the median is the same.
  - The `BodySampler` sort covers the same `[0, written)` range as the old `Array.Sort(_dists, 0, written)`.
  - The two copies are now one tested `FloatSort` (fix 1). `FloatSortMatchesArraySort` checks it against `Array.Sort`
    on random data, repeated values, signed zeros and n = 0/1/2/3/7/64/257/1000. It also checks that entries past n
    are left alone. `FallingWaterScrollOfMatchesTheOldSort` checks that `ScrollOf` gives exactly the old
    `List<float>.Sort()` median on 20 random UV sets with unset UVs and whole-tile wraps.
- **Reused loop/history buffers: no stale entries found.**
  - A room or level change calls `Clear()`, which recycles every shape, staging entry, history list and raw-UV list.
  - A drop (camera cut, `DropAfter`) recycles the shape and its history. `Recycle`/`RecycleLoop` clear the geometry,
    `Seen`, `Measures`, `Velocity`, `LoopFilled` and `LastLoopUpdate`.
  - When a shape is taken over in place (`kept` reused instead of a fresh `Take()`), it keeps its
    `Loop`/`LoopFilled`/`LastLoopUpdate`/`Seen`/`Velocity`/`Measures`. That is what the old code copied across. Its
    geometry is cleared before the copy, and `TextureObject` falls back to the kept one as before.
  - A loop frame overwritten in place is `Clear()`ed first.
  - History UV arrays go back to `_uvPool` and are copied over in full (`raw.CopyTo`, with the count stored) before
    they are read.
  - The look switch goes through `FallingWaterRuntime` → `Shapes.Clear()`.

## 2. Memory (fixed per instance, nothing unbounded)

There is one `EffectsRuntime`, so one `EffectDrawView` and one `EffectBlend`, in field and in battle alike.
- **Decode frames** (`Capture`, `_atLatest`, `_atMix`; `_verifyFrame` only under `--fx-verify`), 16384 vertices /
  32768 indices: positions 192 KiB + colours 256 + UVs 128 + indices 128 + flags 16 + wire indices 64 ≈ 0.8 MiB each,
  so ≈ 2.4 MiB.
- **`EffectBlend`**: kept + from (positions, colours, flags) 2 × 464 KiB, plus starts 448 KiB ≈ 1.4 MiB. The CPU
  `Positions`/`Colours` are now 0, where they used to be 1024-entry arrays.
- **Rest**: `_indices` 128 KiB, the static `_colourStarts` 256 KiB, and the `FallingWaterShapes` pre-warm (16 + 64
  shapes at 256 vertices / 384 triangles, 24 UV arrays) ≈ 0.9 MiB.
- **Total ≈ 5.3 MiB fixed**, against ≈ 1.3 MiB before. That is fine for a desktop player.
- Growth is bounded. `Grow` keeps whatever was largest, so a run holds the largest capture seen rounded up to a power
  of two (at most 2× the need), as before. The pools hold only what was live at the peak. `_uvPool` gets back exactly
  the arrays it lent.
- **Found and fixed (fix 2).** `Frame` pre-sized its decode scratch (flags, wire indices, a 128-entry `_names`)
  whenever it had ≥ 8192 vertices. The always-1x states (up to `AtKept` = 160 `Frame(n, m)` copies, never decoded)
  could each carry ≈ 130 KiB of unused scratch: up to ≈ 20 MiB in a big effect at 1×. A `decodes` flag now picks this.
  The default `Frame()` decodes; the copies don't.

## 3. Tests

- **Report's M2** (`EffectBlend._at`/`_nth` back to capacity 0), re-run: fails
  `EffectBlendBeginAndStartsDoNotAllocateForBattleScaleCaptures` and
  `EffectBlendMatchDoesNotResizeDictionariesForOpeningDrawCount`, as reported.
- **My mutation** (`Measure` takes `new Vector2[raw.Count]` instead of `TakeUv`): fails
  `FallingWaterShapesLoopTurnoverAndReentryDoNotAllocate`. Both mutations were reverted.
- **`GrowRoundsToPowerOfTwoWithHeadroom`** asserted a fixed `4096`. It now checks properties over a grid of
  start/need values: the length is kept when it is already enough; otherwise it is at least the need, under double,
  and a power of two from 16 up; and a later need up to the new length allocates 0 B.
- **New tests**: `FloatSortMatchesArraySort`, `FallingWaterScrollOfMatchesTheOldSort` and
  `CopiedFramesKeepNoDecodeScratch` (copied frames hold no scratch and still decode).

## Fixes

- 159649d7c `review(fx-battle-allocs): one tested FloatSort for both heapsorts`: `Runtime/Effects/FloatSort.cs` plus
  2 tests.
- f7f2664ff `review(fx-battle-allocs): decode scratch only for decoding frames`: the `Frame(…, decodes)` flag, a
  test, and the property-based `Grow` test.

## Checks

- `tools/unity.sh check`: compile ok (EXIT 0).
- `tools/unity.sh test EditMode "Effect|EffectDraw|AllocCounter|BenchProbe|PyreSmoke|Fire|FallingWater|FxCapture"`:
  299 total, 295 passed, 0 failed, 4 skipped (the known float-RT shader tests under `-nographics`). All 11
  `EffectAllocTests` pass.
- Live, player at ce698e3d6 (native rebuilt and installed after the merge):
  - **Sweep** `xleft.sh --host x-left sweep 7 15 27`: 3/3 PASS, 3 exact map/update matches. Mean RGB difference
    7 → 9.263, 15 → 6.891, 27 → 6.681, all within 12/255; the lane's run had 9.302 / 6.893 / 6.681.
  - **`--selftest-effects-battle --devsave=7 --fx-verify`** (x-left, hidden): PASS, 0 mismatch lines. This battle
    (cdsp00_a) had one effect draw, too few captures to reach the 120-capture summary line.
  - **`--bench=battle --devsave=105 --battle=34,0,0 --fx-verify`** (x-left, 10 s): 360 captures, 358 blended
    starts, 0 mismatches.
  - **`--probe-alloc` battle** (`--bench=battle --devsave=105 --battle=34,0,0`, x-boss hidden, 3837 frames): every
    `probe/fx.*` span is 0 B/frame, `fx.blend-begin` and `fx.tick` included (`fx.starts`, `fx.read-decode`,
    `fx.build-all`, `fx.upload`, …).
- Both boxes cleaned: x-left (431 MB) and x-boss (248 MB).

## Follow-ups

1. Bench GC is still ≈ 0.86-0.9 KB/frame outside the fx spans. That isn't this lane's code; a probe sweep of the
   other spans would find where it comes from.
2. The `--selftest-effects-battle --devsave=7` battle has too few effect captures for an fx-verify total line. A
   self-test that prints its verify count at the end, or a busier battle, would make that check say more.
3. `FireDetector.MedianInPlace` (`Array.Sort(buf, 0, count)`) and `ClothFallback` (`proj.Sort()`) use the same
   allocating Mono float sorts. They run at detection or build time, not every frame, so they could move to
   `FloatSort` if they ever show up in a probe.
