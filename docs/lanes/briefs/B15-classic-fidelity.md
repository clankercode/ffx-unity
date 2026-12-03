# Lane B15 `classic-fidelity`: close the sweep to 100/110 before the remaster drifts

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree);
- `docs/superpowers/specs/2026-12-03-ffx-unity-design.md`, section 7.1 ("Classic stays the yardstick") and 14;
- `docs/reference-oracle.md`;
- `docs/lanes/briefs/B2b-world-fixes.md` (the lane before you) and its findings in
  `../world-fixes/.scratch/b2b/` (read only: the `no-vfx-*`, `stock-*`, `srgb-*` and `unorm-*` probes);
- the full sweep's notes, `.scratch/sweep-c5a2bda/before-after.md` in the main tree (every save, before and after,
  the outliers classed by eye, with pictures and diffs alongside);
- `unity/FFXUnity/Assets/FFXU/Runtime/` (`ClassicPost`, `ClassicMaterials`, `StateView3D`, `MapLayers`,
  `Shaders/`, and `Effects/` apart from `Effects/Remaster/`);
- gd-ffx's view of the same things (`upstream/gd-ffx/godot/src`), which the oracle's pictures come from.

Write in English.

## Why

The owner, 2026-12-03: "with color matching, well i guess doing it now is better than later because later will be
after we add more effects and upgrades visually. like when we add better lighting, shadows, etc. We'll end up
drifting quite a bit from the reference." Design 7.1 sets the target: at least 100 of 110 developer saves within
12/255 of the oracle, with every remaster feature off, before the remaster's lighting (R2) starts. Each save still
over the line is explained as the reference's own problem (another moment, the reference's approximation, UI in
the shot).

## Where things stand

- B2b fixed the missing-UV class (glTFast dropped texture sets after a gap; ffx-import now fills the gaps, cache
  format 7). Five of the six magenta/green saves pass; save 66 is at 13.7. The owner's Besaid temple is fixed.
- B2b refuted the sRGB lead: the bright effects are not the decode target's format. Turning the Main effects pass
  off brings save 4 from 19.0 to 7.3, so the brightness comes from how the classic effect draws blend or how much
  they draw, not from the world.
- The c5a2bda sweep: 110/110 self-checks pass, 78/110 at or below 12/255, median 7.627, worst 73.276. Rerun the
  full sweep on your worktree first: it is your baseline, and it includes B2b's fix.

## Scope, in this order

1. **Classic is forced in the sweep.** `tools/sweep.py` runs every save with the look and every effect set to
   Classic, whatever the user's settings say (a command-line flag the player honours, such as `--look=classic`),
   and the report says so. If a remaster feature is on anyway, the save fails. R1 (fx-remaster) is adding the
   "Effects: Classic / Remastered" setting; read its keys from `UserSettings.cs` on `ffxu-dev`.
2. **Effects drawn too bright** (15 saves: 3, 4, 5, 20, 51, 53, 67, 69, 72, 91, 96, 102, 105, 108, 109). Find out
   why the classic effect draws come out brighter than the oracle: the blend equation and factors per render state,
   the order against the post's tone curve and gamma, alpha scaling (the PS2's 0x80 = 1.0), double draws, the glow
   or bloom variant, the fog colour applied to additive draws. Prove the cause on one save before changing
   anything, then fix it for the class. Save 51's lightning is timed; check the reference's update first.
3. **Lighting and colour leftovers:** 10, 12, 63, 66 (13.7), 81, 85, and 59's red and green doorway.
4. **Save 61's fog**, the worst save: the oracle has dense white fog nearly everywhere.
5. **Layer cutouts:** 17, 62.
6. **Camera and timing:** 6, 22, 24, 30. Tell a real fault from a reference taken at another moment or with
   dialogue on screen; the latter is the reference's problem, and goes in the report with its picture.

For each save: what's wrong, the cause, and the fix, or why it's the reference's problem.

## Checks

- **Per fix:** a before and after picture against the reference, and the mean difference, in `.scratch/b15/`
  (never committed).
- **The gate:** a slice lands only if the full sweep's pass count (saves at or below 12/255) does not drop, with
  Classic forced. Report the count before and after each slice.
- **Self-checks:** `--selftest-devsave --devsave=7` and the effects self-test still pass.
- **Builds and tests:** EditMode tests, then the Linux build. The privacy check passes.

## Files

You own:
- the classic world path B2b owned: `ClassicPost`'s colour path, `ClassicMaterials`, `ClassicSurface.hlsl` and the
  classic shaders, `MapLayers`, the classic parts of `StateView3D`;
- the classic effect draw: `EffectRenderPasses`, and the blend and render-state code in `EffectDrawView*`;
- `tools/sweep.py` and `tools/compare-refs.py`;
- the classic import in `native/ffx-import`, if a fix needs it.

Lane R1 (fx-remaster) owns `Effects/Remaster/` and has small named hunks in `EffectDrawView.Rendering.cs` (the
skip for replaced effects) and `EffectsRuntime.cs` (the registry hook). Leave those hunks alone, merge `ffxu-dev`
often, and if you must change the same lines, tell the lead first. Lane B11 (viewport, later) will touch
`ClassicPost`'s target allocation; keep your `ClassicPost` changes to the colour path.

Commit in your worktree, `lane(classic-fidelity): ...`. When a slice is green and the gate holds, ask the lead to
land it. Report at most 400 words.
