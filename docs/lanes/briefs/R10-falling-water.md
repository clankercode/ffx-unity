# Lane R10 `falling-water`: falling water remastered

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test boxes through `tools/xleft.sh`, commit messages without attribution lines). Read the design spec's sections
7.5 and 7.6 (`docs/superpowers/specs/2026-12-03-ffx-unity-design.md`): what ships and what never does. An Opus lane.

## Why

The owner, 2026-12-05 20:54, after reporting the waterfall flashing in the Valefor and Garuda battle (developer save
7, `--battle=8,0,4`): "we should consider the waterfall an opportunity to remaster those parts of the game, too
(falling water generally might be a good scope)". BACKLOG, Remaster look: "Falling water remastered". In the
Remastered look: flowing water with foam, mist and spray where it lands, smooth at every game speed and frame rate.
Classic stays the game's own. The owner asked for a choice gallery (water styles) before building.

The owner also asked that every 3D animation be smooth, never stepping at the game's 30 Hz.

## What FFXU knows already (read it first)

- **What the Besaid falls are made of:** lane B43 `always-1x` measured it. `Runtime/AlwaysAtOne.cs` lists the falls
  by effect id (`<level>-fp<n>`, `EffectOwners.IdAt`): in battle `bsil05_a-fp0`..`fp8`, the falling-water strips and
  spray; in the field `bsil05`'s sheets (fp4, fp16), strips and splashes, and **not** fp17 (the frame buffer's
  ripple), fp46 or fp48. Read the comments there and `EffectDrawView.AtOne.cs`: those draws already play on their own
  clock above ×1.
- **Effect replacements:** `Runtime/Effects/Remaster/` (`EffectReplacements.cs`, `RemasterRuntime.cs`): how R1's
  footsteps and the pyreflies replace a game effect in Remastered only. Lane B59 `intro-fire` (under review) adds
  `Runtime/Look/Fire/`, a detector that swaps the opening's flame cards for a Remastered fire; read it as a second
  example once it lands, but don't edit it.
- **Water elsewhere:** lane R8 `underwater` (landed 2e032c8, `Runtime/Look/Underwater/`) and foliage's water finder
  (`FoliageRuntime.WaterLevel`, `WaterArea`). Reuse, don't write a second finder.
- **The look passes:** `Runtime/Look/` (`LookPasses.cs`, `README.md`), `Caustics/`, `ScreenPasses/`.

## What to do

Make one commit for each step. If the next step turns out large, stop after the current one and say so in the report.

1. **Survey and plan.** Find the falling water in the game beyond Besaid: list each place (map, field program or
   battle map, what it's made of: mesh with a scrolling UV, texture frames, effect strips, particles), with one
   picture each, for at least Besaid (field and battle), Kilika, the Moonflow or Djose, Macalania and the Calm Lands
   or Mt. Gagazet if a developer save reaches them. Write `Runtime/Look/FallingWater/README.md` (no local paths): how
   FFXU will find falling water (by effect id, by texture, by material), how it hides the game's in Remastered only,
   and each part of the new look with its cost target. Send the lead a short progress note after this step.
2. **Three styles, shown to the owner.** Build three quick styles on the Besaid falls (field, developer save 7 and
   the room with the falls; and the battle, `--battle=8,0,4`), for example:
   - **A, the game's water, smoothed:** the game's own textures, scrolled smoothly at any speed, with soft foam and
     mist added where it lands.
   - **B, a new water sheet:** a shader with flowing streaks, refraction of what's behind, foam at the top and bottom,
     and spray particles.
   - **C, a cinematic fall:** B plus volumetric-looking mist that drifts, light shafts, and wet rocks around it.
   Put a 60 fps clip and a still of each, beside Classic, in a choice gallery at `~/served-html/ffxu/falling-water/`
   (follow `~/.llm-general/skills/choice-gallery/SKILL.md`; run the server in the background with a log, not under
   a monitor). Tell the lead the URL and stop there until the owner picks.
3. **Build the pick** for every place from step 1 that the detection finds. Settings › Graphics "Falling water":
   Classic (the game's) or Remastered (default in Remastered); `--falling-water=classic|remastered`.
4. **Live on the test box.** Before and after pictures and a 60 fps clip of each place; ×1, ×2 and ×4 with no
   flashing and nothing stepping at 30 Hz; the cost, off against on.

## Checks

- The 3-save sweep (7, 15, 27) stays exact at ×1; Classic is unchanged.
- Cost on x-left with `--exclusive` (≤300 s), 1920×1080, at the Besaid falls: GPU, main-thread work minus waits and
  the render thread (mean and p95), off against on, plus the GPU-others line. Frame time is work, not the gap. The
  budget is a guide (well inside >100 fps); report the numbers.
- `tools/unity.sh check`, `tools/unity.sh test` (EditMode, 0 failed; tests for the detection rule and the setting),
  `python3 -I tools/check-privacy.py`.

## Files you own

- New: `Runtime/Look/FallingWater/` (the detection, the look, its shaders under `Resources/`, its README), its
  tests and a self-test `--selftest-falling-water`.
- The hide of the game's falling water in Remastered, kept small, wherever the draws turn out to be.
- One Graphics setting row (`OptionsPanel.cs`), its field in `UserSettings.cs`, your flag.

Other lanes now: intro-fire (B59, under review; `TextureAnimations.cs`, `Runtime/Look/Fire/`, `ScreenFadeView.cs`),
flora (R9, under review; `Runtime/Look/Flora/`, `Runtime/Look/Foliage/`), anti-aliasing (B63, under review; a
Graphics row, `StateView3D.cs`), debug-launcher (B44, under review), background-power (B61; a Display row), battle-
cameras (B52; a Battle row), lua-mods (B62; a Mods page). Keep your `OptionsPanel` and `UserSettings` edits to your
row and field. Don't edit `AlwaysAtOne.cs` or `TextureAnimations.cs`; if you need a change there, say so.

Merge `ffxu-dev` before you start, and again before you say ready. Unity re-saves settings assets during checks;
restore them before committing (RULES). Run players only through `tools/xleft.sh`: x-left for clips and cost, and
x-boss hidden runs (`--host x-boss run --headless`) for pictures. Developer saves only.

## When done

Write `.scratch/falling-water/REPORT.md` in the worktree: the survey, the owner's pick, the before-and-after
pictures and clips (paths), the cost table, the checks with their numbers, and what still reads wrong. Commit on
`lane/falling-water`, then message the lead "ready falling-water <sha>". A review follows (RULES).
