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
2. **The sweep's remaining failing classes.** The full 110-save sweep is running now (dev-tools; `.scratch/sweep-c5a2bda/report.json`
   in the main tree, done in about an hour). Take its failing saves in this order:
   - magenta/green lighting (saves 18, 46, 65, 66, 88): review-world's colour-morph fix may have cleared them;
     confirm first;
   - camera and timing (6, 22, 24, 30): tell a real fault from the reference taken at a different moment;
   - layer cutouts (17, 62);
   - save 20's and save 29's character shading (Tidus);
   - save 61's fog.

   For each: what's wrong, the cause, and the fix, or why it's the reference's problem (for example a reference
   that shows UI).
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

You own the classic world files listed above (with lane B2 done and reviewed). Lane R1 (fx-remaster) is changing
`Runtime/Effects/`; stay out of it. Commit in your worktree, `lane(world-fixes): ...`. When a slice is green, ask
the lead to land it. Report at most 400 words.
