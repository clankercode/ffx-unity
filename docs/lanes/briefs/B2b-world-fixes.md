# Lane B2b `world-fixes`: missing textures and the sweep's remaining failures

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree);
- `docs/superpowers/specs/2026-12-03-ffx-unity-design.md`, sections 7.1 and 14;
- `docs/reference-oracle.md`;
- `unity/FFXUnity/Assets/FFXU/Runtime/` (`StateView3D`, `ClassicLibrary`, `ClassicMaterials`, `MapLayers`,
  `GltfExtras`, `Shaders/`);
- `native/ffx-import` (the classic import);
- gd-ffx's view of the same things (`upstream/gd-ffx/godot/src`).

Write in English.

## Why

The owner, 2026-12-03: "some gfx things are a bit glitchy -- like some textures not visible (eg tidus's hood in
some of the scenes with wakka after besaid beach)". These are classic-path bugs and get fixed at the root. The
glitchy effects (pyreflies, sand footsteps) are lane R1's, not yours.

## Scope

1. **Missing textures on characters.** Tidus's hood is invisible in the scenes with Wakka after Besaid beach.
   - Find the developer saves or scenes that show it (the Besaid saves after 7; use `--devsave=N` and the sweep's
     pictures).
   - Compare against gd-ffx's reference for the same moment, and find the cause. Candidates:
     - a texture-swap or material-switch the game drives per scene (the `op_md_tex0_change` texture changes, the
       model-part visibility bits, the alpha or test modes);
     - a second UV set;
     - a texture the import dropped;
     - a part hidden by a zero matrix wrongly (review-world's 6be78fd changed how hidden parts are treated: check
       that first).
   - Fix it at the root. Then search for the same class of fault on the other party members and the NPCs.
2. **The sweep's remaining failing classes.** The full 110-save sweep on `c5a2bda` is done. Read
   `.scratch/sweep-c5a2bda/before-after.md` in the main tree (every save, before and after, with the 32 outliers
   classified by eye) and its pictures and diff images alongside. The summary:
   - 110/110 self-checks pass;
   - 78/110 are at or below 12/255, the same count as the `7118900` baseline (five in, five out);
   - the median is 7.991 → 7.627 and the worst is 81.731 → 73.276.

   Take its failing saves in this order:
   - **Effects drawn too bright: a new regression, first.** These saves got worse between the two builds:
     - 4 (+11.6, cyan writing on the walls only in Unity);
     - 51 (+36.6, a lightning bolt, a flash and bright sheets);
     - 53 (+16.0, the sheets much brighter);
     - 96 (+9.8, the sky specks merge into bright cyan clusters);
     - 72 (bloom too broad);
     - 91 (mist too bright);
     - 67, 69, 102 and 105 (the haze nearly white, an opaque blue rectangle).

     A lead to check, not a conclusion: review-world's `39a386f` made the decode target `R8G8B8A8_SRGB`, and the
     effects passes after it (`EffectRenderPasses`' after-post geometry pass) may now blend additively in linear
     rather than in gamma, as the PS2 did. Prove or refute that with one save before you change anything. Save 51
     may instead be a moment mismatch (the lightning is timed); check the reference's update first.
   - **Magenta/green lighting:** 18, 65, 66, 88, and 59's red and green doorway. Save 46 is fixed now. Find what
     still differs on these maps.
   - **Camera and timing (6, 22, 24, 30):** tell a real fault from a reference taken at another moment. Saves 59,
     65 and 66 also don't reach the exact update.
   - **Layer cutouts (17, 62).**
   - **Save 20's orb** (its ring and flare against the oracle's soft glow). Save 29 passes now.
   - **Save 61's fog** (the worst: the oracle has dense white fog almost everywhere).

   For each: what's wrong, the cause, and the fix, or why it's the reference's problem (for example a reference
   that shows UI or dialogue).
3. **Leftovers from the world review:**
   - string shader property names in the morph code: use cached IDs;
   - `tools/compare-refs.py` throws a traceback on a missing file: give a clean error.

## Checks

- **Per fix:** a before and after picture against the reference (`.scratch/b2b/`, never committed) and the mean
  difference.
- **The sweep:** rerun the affected saves through `tools/sweep.py` on your build. Report the pass count before
  and after.
- **Self-checks:** `--selftest-devsave --devsave=7`, and the effects self-test, still pass.
- **Builds and tests:** EditMode tests, then the Linux and Windows builds. The privacy check passes.

You own the classic world files listed above (with lane B2 done and reviewed), and `ClassicPost`'s colour path.
Lane R1 (fx-remaster) is changing `Runtime/Effects/`; stay out of it. If the brightness fix belongs in
`EffectRenderPasses`, send the lead the cause, the proof and the exact hunk, and the lead routes it. Lane B11
(viewport) will touch `ClassicPost`'s target allocation later; keep your changes there to the colour path. Commit in your worktree, `lane(world-fixes): ...`. When a slice is green, ask
the lead to land it. Report at most 400 words.
