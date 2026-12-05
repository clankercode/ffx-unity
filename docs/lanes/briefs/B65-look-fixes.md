# Lane B65 `look-fixes`: fire, flora and anti-aliasing review follow-ups

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test boxes through `tools/xleft.sh`, commit messages without attribution lines). An Opus lane.

## Why

Three Remastered-look lanes landed on 2026-12-06 with named follow-ups from their reviews (`docs/lanes/BACKLOG.md`:
"The opening's fire", "More plant life", "Upscaling and anti-aliasing that work"). Each is small and in code no
running lane owns. Fix them in one lane, one commit each, smallest change that works.

## What to fix

1. **Detected fires replace the game's card, not draw over it.** `Runtime/Look/Fire/`: only the opening campfire
   (`znkd06-fp0`) is registered with `EffectReplacements`; a brazier found by `FireDetector` gets the new flame on top
   of the game's card, which still draws (Kilika temple, developer save 18: compare `--fire=off` with on). Register
   (or otherwise hide) each detected id the way the campfire is, so the game's card is hidden in Remastered with the
   fire on, and shown again with `--fire=off`, in Classic, and after leaving the room. Kilika has 12 cards against
   `FireDetector.MaxDetected = 10`: say whether the cap should rise (cost) or the extra cards stay the game's.
   Keep the S.S. Liki lamps (developer save 12, `slik04`) the game's.
2. **Cheaper firelight.** The light pass is a 112-unit cube (`LightRadius` up to 56) that covers the screen at the
   campfire, one depth load per pixel: GPU +0.557 ms. Try a radius around 20 (or the light at half resolution);
   keep the look on the ground near the fire (pictures before and after, the opening's campfire and Kilika).
3. **Prop shadows survive a Shadows switch in planted rooms.** `Runtime/Look/Shadows/ShadowSettings.cs`
   `HasMapShadowMaterial` (near line 162) matches only `FFXU/Classic/Map`, so switching Shadows Off → Low/High
   inside a room drops the swapped `FFXU/Foliage/Map` and `FFXU/Flora/MossMap` casters (21 → 6 in `bsvr00`,
   developer save 10). Accept those shaders; a test.
4. **No sea grass on Kilika's river reflection.** `Runtime/Look/Flora/FloraUnderwater.cs`: in `klyt00` (developer
   save 15) the game's upside-down reflection geometry sits below the river plane and grew 249 plants. Skip
   mirrored meshes (negative determinant / flipped normals) or require real seabed depth; a test.
5. **No multisampled glow blur.** `Runtime/ClassicPost.cs` `GlowPass`: its blur targets inherit `msaaSamples`
   under MSAA (memory and bandwidth only). Set `msaaSamples = MSAASamples.None` on their descriptors.

## Checks

- The 3-save sweep (`tools/xleft.sh sweep 7 15 27`) exact at ×1; Classic unchanged.
- Pictures (hidden x-boss runs, `tools/xleft.sh --host x-boss run --headless`): Kilika temple (save 18) fire on and
  off; the opening campfire (`--selftest-intro-fire`, see `IntroFireSelfTest.cs`); `bsvr00` (save 10) Shadows Off →
  High casters counted in the log; `klyt00` (save 15) before and after. Put them in `.scratch/look-fixes/`.
- Cost of item 2 on x-left with `--exclusive` (≤300 s) at the campfire: GPU, main-thread work minus waits and the
  render thread (mean and p95), before and after, plus the GPU-others line. Frame time is work, not the gap.
- `tools/unity.sh check`, `tools/unity.sh test` (EditMode, 0 failed), `python3 -I tools/check-privacy.py`.

## Files you own

`Runtime/Look/Fire/`, `Runtime/Look/Shadows/ShadowSettings.cs` (that one method),
`Runtime/Look/Flora/FloraUnderwater.cs`, `Runtime/ClassicPost.cs` (the GlowPass descriptors only), their tests.
Don't edit `AlwaysAtOne.cs`, `TextureAnimations.cs` or `Runtime/Effects/Remaster/EffectReplacements.cs` beyond
reading; if the replacement needs a new hook there, say so first.

Other lanes now: falling-water (R10; `Runtime/Look/FallingWater/`, may read `EffectReplacements`), room-graph (B64;
`Runtime/Debug/RoomGraph/`), background-power (B61), battle-cameras (B52), lua-mods (B62).

Merge `ffxu-dev` before you start and again before you say ready. Unity re-saves settings assets during checks:
restore them before committing (RULES). Developer saves only.

## When done

Write `.scratch/look-fixes/REPORT.md` in the worktree: each fix and its commit, the pictures' paths, the cost table,
the checks with their numbers, and anything left. Commit on `lane/look-fixes`, then message the lead
"ready look-fixes <sha>". A review follows (RULES).
