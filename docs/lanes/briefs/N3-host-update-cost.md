# Lane N3 `host-cost`: find what makes a game update slow, and make it cheaper

Read `docs/lanes/RULES.md` first; its rules apply here.

## Why

The goal is a smooth picture at more than 100 fps. FFXU draws at that rate, but it can only show the game updates the
core hands it. When one update takes longer than the game's 33 ms frame, the core folds several logic ticks into it
(`Sg_FrameSync`, `ffx-sg/src/state.rs` ~3509-3520, at most 9), and the frames in between never exist to draw. Lane B27
`game-frames` measured this on x-left with the GPU and CPU to itself (2026-12-05, stamp 20261205-093827-1327216):

| Scene | update_ms mean / p95 | updates/s | ticks per update |
|---|---|---|---|
| Developer save 1, Baaj (`bjyt02`), ×1 | 25.8 / 37.4 | 14.4 | 2.07 |
| Developer save 7, battle, ×1 | 14.7 / 19.1 | 29.2 | 1.02 |
| Developer save 7, battle, ×4 | 10.4 / 79.1 | 65.0 | 1.39 |
| Developer save 15, Kilika woods (`klyt00`), ×1 | 14.8 / 17.4 | 21.7 | 1.06 |

So Baaj steps at ×1, the battle at ×4 has 79 ms spikes at p95, and Kilika's woods make only about 21 logic ticks a
second at ×1 and ×2 (game time runs at 0.7× real time at ×1) even though an update costs only 15 ms.

B27 fixes FFXU's own drawing (every effect frame, blending limits by ticks per update, blended effect geometry). This
lane is the other half: the core's own cost.

## What to do (in this order)

1. **Profile Baaj at ×1.** Use the host's hitch sampler (`FFX_HOST_HITCH_MS`, `--host-hitch-ms=`; see
   `docs/upstream/ffx-host-movie-decode-wait.md` for how it was used) and B27's recorder (`--selftest-game-frames=DIR`,
   on lane `game-frames`; merge `ffxu-dev` once B27 lands, or cherry-pick only the recorder). Find where the main
   thread spends a slow update: the game's own work, the host's emulation of a Windows or Phyre call, a wait, a copy,
   or FFXU's snapshot and capture code (`native/ffx-unity-core`). Name the top three with their share of the time.
2. **Kilika's woods at 21 ticks a second.** Find why `Sg_FrameSync` holds one tick per update there when the update is
   cheap: what paces the loop (a wait, the frame limiter, a vsync stand-in, `Sg_CanSpeedUp`)? Compare with Besaid
   (save 7), which makes 29 a second.
3. **The battle's ×4 spikes.** Find what the 79 ms p95 updates are doing (loads, shader compiles, a GC, a host call).
4. **Fix what's FFXU's,** in `native/ffx-unity-core` or the Unity side: snapshot copies, captures, allocations, locks.
   Each fix comes with a native test and a before/after measurement.
5. **What's in ffx-rust** (the host or the game's port) goes as a write-up and a patch in `docs/upstream/`, like the
   existing ones. If a patch is small, safe and measured, carry it through `docs/upstream/carried-patches.txt` (the
   lead decides; ask first). Never edit `upstream/` itself.

## Checks

- Every measurement uses `--exclusive` (at most 300 s each), and quotes the run's "GPU during the run" and CPU lines.
- Before/after: update_ms mean and p95, updates/s and ticks per update, for the four scenes above.
- At ×1, saves 7, 15 and 27 still match their checkpoints exactly (the 3-save sweep).
- Native tests and clippy clean; EditMode green.

## Files you own

`native/ffx-unity-core` (what you change, with tests), new write-ups and patches in `docs/upstream/`, and a short
`docs/performance.md` with the method and the numbers. Coordinate with lane B27 before touching
`Runtime/GameStateView.cs` or `Runtime/Effects/`.
