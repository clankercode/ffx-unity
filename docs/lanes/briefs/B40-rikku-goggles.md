# Lane B40 `rikku-goggles`: Rikku's goggles drawn as the game draws them

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test box through `tools/xleft.sh`, commit messages without attribution lines).

## Why

The owner, 2026-12-05, playing build 034: "rikku's goggles are still broken I think, at least visually."
(`docs/lanes/BACKLOG.md`, "Rikku's goggles still look wrong".)

## What FFXU does now (read it first)

Lane B22 (`baaj-models`, landed e03b7dd; brief `docs/lanes/briefs/B22-baaj-models.md`, evidence
`.scratch/landed/baaj-models/`) found that the game swaps Rikku's goggles by hiding model parts:
- `Ch_ModelSetHide` hides a part.
- An event shows her face without goggles (`Native_7080_ChrSetAltParts`); another hides any part
  (`Native_5054_ChrSetPartHide`).
- FFXU reads the hidden parts each update (`FfxGame.HiddenPartsInto`). `Runtime/HiddenParts.cs` cuts a hidden
  submesh away through its material's alpha test (a per-renderer property block).
- `ClassicLibrary.cs` maps each submesh to its game model id (`PrimitiveModelIds`).

This was proven only on developer save 3 (`--pose-watch=40 --pose-tap --pose-closeup=c041`, with
`--no-hidden-parts` for the before picture). The owner still sees something wrong. "At least visually" may mean:
- the wrong part shown;
- the goggles in the wrong place (on her face, her head or her hand);
- a texture or transparency problem (the lenses);
- parts drawn twice.

Nobody has looked at her in the owner's save yet.

## The owner's save (read-only)

- The save: the main tree's `.scratch/owner-2026-12-05/klikk/ffx_032-before-klikk`. It is just before Klikk; Rikku
  arrives with the Al Bhed during that fight.
- Copy it into your lane's x-left folder and load it with `--loadpack=<copy>`.
- Never write to the original. Delete every copy on x-left when you're done.

## What to do

One commit each; stop after any step if the next turns out large, and say so in the report.

1. **Look first.**
   - **Save 32:** Rikku close up, in both looks, at every moment she's on screen:
     - her arrival in the Klikk fight;
     - the battle;
     - the cutscene after it, where she takes the goggles off.
   - **The Al Bhed boat later** (a developer save there: `--list-devsaves`, `tools/sweep.py`'s list), and any other
     scene with her goggles on her head or in her hand.
   - **Tools:** `--pose-closeup=<model>` (`PoseSelfTest.cs`) shows which parts are drawn. `--selftest-pose` logs the
     hidden parts. `--no-hidden-parts` gives the before.
   - **Compare with how the game draws her:**
     - the reference pictures (`tools/shared.sh`, RULES);
     - gd-ffx (`upstream/gd-ffx`, read-only), which draws the same models;
     - ffx-rust's model and texture code (`upstream/ffx-rust/crates/`).
   - Write what's wrong into the report with pictures before fixing: part, place, texture, blend or sort order.
2. **Fix it** where it is:
   - **hidden parts:** `HiddenParts.cs`, or the native read;
   - **materials:** the lens's blend or alpha in `ClassicMaterials`;
   - **the part's binding:** which bone holds the goggles;
   - **the texture.**
   Add tests where the cause allows: a hidden-part mask case, a material's blend choice.
3. **Live on the test box.** Before and after pictures in both looks of every moment from step 1, and one 60 fps
   clip of the goggles-off moment.

## Checks

- The 3-save sweep (7, 15, 27) stays exact at ×1.
- B22's developer save 3 goggles check still passes.
- Gates:
  - `tools/unity.sh check`;
  - `tools/unity.sh test` (EditMode, 0 failed);
  - native tests and clippy if native changed.

## Files you own

- `Runtime/HiddenParts.cs`;
- the hidden-parts read in native;
- `PoseSelfTest.cs`;
- the lens or goggles material choice in `ClassicMaterials.cs` / `ClassicLibrary.cs`, kept small;
- your tests.

Other lanes now:
- smooth-3d: `StateView3D.cs` blending; ask the lead before touching `StateView3D.cs`;
- shadows: lights, and shadow casting in `ClassicLibrary.cs`; small, separate lines;
- ctb-portraits, the battle-polish review, foliage, first-person-turn, cloister-all and the Kiro sphere-grid job.

Merge `ffxu-dev` before you start and again before you say ready. Unity re-saves settings assets during checks:
restore them before committing (RULES).

## When done

Commit on `lane/rikku-goggles`, then message the lead "ready rikku-goggles <sha>" with:
- what was wrong, with pictures;
- the fix;
- the before and after pictures and the clip (paths);
- the checks with their numbers;
- anything left over.
