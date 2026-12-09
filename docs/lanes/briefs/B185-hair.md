# B185 hair: smooth Classic Tidus, steady Wakka hair, livelier party hair

Owner bug reports (2026-12-09, builds 104), read-only copies under
`/data/projects/ffx-unity/.scratch/owner-2026-12-09/reports/`:
- `2026-12-09_1857_lchb08` (Classic, Stadium pool cutscene, ×1.5): "classic look here has polygons / unsmooth
  normals for tidus's body."
- `2026-12-09_1929_luca06` (Remastered, cutscene, ×1.5): "wakka's hair in cutscenes can be a bit jelly like, at the
  bottom-front of his pompadour type thing. and some minor visual glitches by the looks (top left hair in
  screenshot)".
- `2026-12-09_1930_luca06`: "it'd be neat if we could remaster hair more generally, particularly of the party
  characters. Yuna's could be more reactive when she moves for example. Fits well with the high-poly".

Code: `Runtime/Look/ModelDetail/` (high-detail `c10x` models, `LoopSubdivider`, `NormalSmoother`,
`HighDetailClothDrape`, `HighDetailClothRetarget`, README), `Runtime/Animation/ClothChains.cs`,
`Runtime/Effects/ClothView.cs`, `ClassicMaterials.cs`/`ClassicLibrary.cs` (Classic look). History in
`docs/lanes/BACKLOG.md`: B143 faceted-models (SSAO normals, Remastered only), B165 shadows-outlines (lchb08 Classic
pool cutscene not reproduced: "needs a picture at update N for held cutscenes"), B116 hands-smooth, B158 hd-faces
(Wakka's hair is "single-bone displacement").

## Do (fix the class, not the one shot)

1. **Classic faceting (lchb08):** find why Tidus's body is faceted in Classic here. Check whether the Classic look
   draws this model (cutscene or swimsuit variant?) with flat or split normals, whether it skips the smoothing the
   field models get, and which other models share the cause. Fix it for every model that has it, with a census of the
   models checked. If the scene can't be reached with a developer save, build the "picture at update N" tool B165
   asked for, or reproduce on the same model elsewhere.
2. **Wakka's hair:** find the jelly wobble at the bottom-front of the pompadour (spring too soft, wrong pinning of
   the root, a bone weight that crosses into the face, or the ×1.5 time step) and the glitch at the top left of the
   screenshot. Fix it for the class (every hair or cloth chain with the same setup).
3. **Livelier party hair:** for the party characters (Yuna first), make hair react to motion: secondary motion on
   the hair chains with stiffness per chain, damping, gravity and collision with head and shoulders, driven by the
   drawn game frame (never wall clock), smooth at ×1-×4 and high frame rates, snapping on cuts and room changes.
   Off in Classic, which stays the game's. A setting under Settings › Graphics if it costs more than ~0.1 ms.
4. Pictures and 60 fps clips in `.scratch/` (before/after): Tidus at lchb08 or a stand-in, Wakka in a luca06
   cutscene, Yuna walking and turning, both looks.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "ModelDetail|Cloth|HdFaces|Classic|Hair|Anim"`.
- `tools/xleft.sh sweep 7 15 27` exact.
- Cost: main-thread work, render thread, GPU (mean + p95) with the party on screen, before and after.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **The owner's reports** are read-only copies: read `report.md`, `snapshot.txt`, `screenshot.png`, `map.png` and
  `player-log-tail.txt`; never write into them. Their saves stay where they are: players use developer saves only.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hair`).
    Headless runs are already muted: don't pass `--mute`.
  - Developer saves only (`--devsave=N`; `--battle=...` and `--warp`/room tools reach most places). Never use an
    owner save and never open `~/.config/unity3d/`.
  - While ffx-multiplayer holds x-boss, one FFXU player runs there at a time; use x-left then.
- **Processes:** never `pgrep -f` or `pkill -f`. Stop only the PIDs you recorded.
- **Game data:** nothing derived from the game goes into git; pictures and clips stay in `.scratch/`.
- **The machine:** one Unity job at a time; check `free -g` first and wait while under 10 GB. Code must be
  IL2CPP-safe.
- **Commits:**
  - Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
    `unity/FFXUnity/Packages/`.
  - Then git add, `python3 -I tools/check-privacy.py`, and commit, with no attribution.
  - Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background and keep working.

## When done

Write `.scratch/hair/REPORT.md`:
- line 1: `ready <sha>`;
- then per owner report: the cause, the fix (file:line), the census, the before/after pictures' and clips' paths in
  `.scratch/`, the checks with numbers, the cost, and the owner-check text (what to try in the next build).

Commit it last with `git add -f`. Clean your run folders on both boxes
(`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), then stop.
