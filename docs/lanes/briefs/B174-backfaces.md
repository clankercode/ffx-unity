# B174 backfaces: no model shows its inside, in either look (owner bug 2026-12-09)

The owner, watching the B169 review's x-left run (devsave 12 battle, `--anim-standin=all`): "there are some issues
with drawing backfaces. both on the test models it is using for people, and also on some fiends (eg water flan).
ideally we can avoid this problem for good, maybe just by drawing both face sides? oh though that doesn't help flans
which are transparent and the back side that's drawn is in the front. [...] the texture is of like guts/innards, so
maybe it's meant to be like that? I'm not sure. The heads of the test models definitely seem to show the backface
though."

Screenshot: `/data/projects/ffx-unity/.scratch/owner-2026-12-09/backfaces-standin-flan.png` (read it). The stand-in
heads look hollow (the far inside wall drawn), and the Water Flan's see-through body shows its inner/back surface in
front.

Fix the class (RULES "fix the class, not the instance"). Don't just patch the stand-in head or the flan.

## What to find and fix

1. **Why back faces show.** For each case, find out whether it is:
   - wrong winding (code-built meshes such as `Runtime/Animation/StandInHumanoid.cs`, or the importer's
     handedness flip);
   - a cull mode that FFXU picks wrongly. `Runtime/ClassicMaterials.cs` `StateOf`: characters and layers take
     `StateOf(new MaterialExtras())` and so ignore the game's own pass cull, front-face order and depth write;
   - transparent sorting or depth write: a see-through body with Cull Off and no depth pre-pass draws its far side
     over its near side.
2. **What the game does.** Read the game's material/pass data for the flan (and the other see-through fiends and
   effects-like bodies) from the model's effect pass (`MaterialExtras`, `MapPass`): cull, front-face order, blend,
   depth write. If the game draws the inner surface on purpose (the "innards" texture), match the game. If the game
   culls it, cull it.
3. **The general fix.**
   - Opaque models: the right cull with the right winding, so a closed mesh never shows its inside.
   - See-through models: draw them as the game does. If they need both sides, draw them so the near side wins: back
     faces first, then front faces (two passes), or a depth pre-pass. Do this in the shared character/transparent
     path, so every see-through fiend gets it.
   - Code-built meshes (the stand-in, cards, any procedural mesh): a test that checks every triangle faces outward
     (signed volume or normal vs. centroid).
4. **A census.** A self-test or tool that renders, or checks the data of, every fiend and character model the game
   has and lists the ones whose cull/blend state changed. Pictures of before and after for the worst 10, in both looks.

## Classic

Classic (F7) must look like the game. If the game culls, Classic culls. Run `tools/xleft.sh sweep 7 15 27` and the
battle saves you touch, and show they stay exact, or explain every changed pixel as the game's look.

## Checks

- The owner's case: devsave 12 `--battle=34,0,0` with `--anim-standin=all` (stand-in heads) and a Water Flan battle
  (find a dev save or `--battle=` id that has one). Pictures before and after, Remastered and Classic, on x-left.
- The census above, and the winding test.
- Cost: one battle bench on x-left `--exclusive` (≤300 s). Two-pass transparency should cost under +0.1 ms GPU.
- `tools/unity.sh check`; `tools/unity.sh test EditMode "ClassicMaterial|StandIn|Retarget|Character|Shadow|Outline"`.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/backfaces`) and
    `--mute`.
  - Developer saves only (`--devsave=N`). Never use an owner save and never open `~/.config/unity3d/`.
- **Processes:** never `pgrep -f` or `pkill -f`. Stop only the PIDs you recorded.
- **Game data:** nothing derived from the game goes into git; pictures stay in `.scratch/`.
- **The machine:** one Unity job at a time; check `free -g` first. Code must be IL2CPP-safe.
- **Commits:**
  - Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
    `unity/FFXUnity/Packages/`.
  - Then git add, `python3 -I tools/check-privacy.py`, and commit, with no attribution.
  - Commit each working step.
- **Long jobs:** never sit waiting. Run them in the background and keep working.
- B158 hd-faces (shadows, cloth, `ModelRetarget`) and B173 anim-readers-2 run at the same time. Merge `ffxu-dev` when
  the lead says something landed.

## When done

Write `.scratch/backfaces/REPORT.md`:
- line 1: `ready <sha>`;
- then the cause of each case, what the game does, the fix, the census (counts and the changed list), the pictures'
  paths, the sweep and the cost.

Commit it last with `git add -f`. Clean your run folders on both boxes, then stop.
