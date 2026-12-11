# B230 hair-leftovers: the B227 review's follow-ups (a)-(e)

B227 `hair-sway-seam` landed 0e8d8954c (build 132, owner check 217). Its review
(`.scratch/landed/hair-sway-seam/REVIEW.md`, "Follow-ups") and the BACKLOG entry "HD hair sway seam at the back of
the head" (**Landed 0e8d8954c** note) leave five items:

(a) The hair census (`HairStackTests`) reads each GLB's primitives with the GLB's own materials; the player splits
    a model into two renderers and uses the game's pass states. Standard Tidus has four hair submeshes in the
    census and three in the player. A census on the player's layout would pin what ships.
(b) A hair material drawn by a primitive of the same model's other renderer is not guarded: `HairOnlyMaterialsOf`
    is per renderer and `_hairMaterials` per asset (`ClassicLibrary.cs`, about line 359).
(c) A `HairCopy` material is not returned by `Asset.MaterialsOf`, so a texture animation would not drive it.
(d) `HairStrandComponent.Vertices` and `Normals` are built on every Prepare but read only by tests and the
    self-test.
(e) A cover that outlasts the rest of the watch ends a pose run as PASS without a close-up (`PoseSelfTest.cs`,
    about line 468: the watch end does not look at the wait).

## Start from

`tools/wt.sh new hair-leftovers`. Code: `Runtime/Look/Hair/` (`PartyHairMeshPrep.cs`, `PartyHairRuntime.cs`),
`ClassicLibrary.cs` (`_hairMaterials`, `HairCopy`, `HairOnlyMaterialsOf`, `MaterialsOf`), `PoseSelfTest.cs`,
tests `HairStackTests.cs`, `PoseCloseUpTests.cs`. B227's evidence: `.scratch/landed/hair-sway-seam/` in the main
tree (REPORT.md, REVIEW.md).

## Do

1. **(a)** Make the census see the player's renderer split and materials (the same code path the player uses to
   build the two renderers), or add a second census on that layout. Report the hair submesh count per party
   model on both layouts, and fix any model whose hair slots differ in a way that changes what casts or sways.
2. **(b)** Guard hair materials across both renderers of one model (per asset, not per renderer), with a test
   that puts a hair material on the other renderer.
3. **(c)** Return `HairCopy` materials from `MaterialsOf` (or drive them from the source material's texture
   animation), with a test.
4. **(d)** Build `Vertices`/`Normals` only when a test or the self-test asks for them; measure Prepare before and
   after on c101 (B227: +31 ms once per load).
5. **(e)** A pose run whose cover outlasts the watch fails (or waits, within a bound) instead of passing without a
   close-up. Test it.
6. Fix the class, not the instance: if (a) finds other models with the same split, cover them all.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Hair|PartyHair|HairStack|ClassicLibrary|ShadowSettings|PoseCloseUp"`.
- One HD Yuna close-up pose run (the B227 view, `--pose-closeup-turn=0 --pose-closeup-lift=50`) before and after:
  no new dark seam or wedge. Look at the pictures yourself and list them in the report.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hair-leftovers tools/xleft.sh sweep 7 15 27` stays exact.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hair-leftovers`.
  Developer saves only. `--exclusive` runs at most 300 s. Never touch windows on this machine's desktop. While
  ffx-multiplayer holds x-boss, one FFXU player runs there at a time; use x-left then.
- **Processes:** never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded.
- **Game data:** nothing derived from the game goes into git. The game folder, `upstream/` and ffx-rust are
  read-only. No GPL/LGPL code.
- **The machine:** one Unity job at a time; check `free -g` first and wait while under 10 GB. `tools/unity.sh`
  takes one machine-wide lock: never launch or close the Unity editor directly.
- **Commits:** restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/` first; then git add, `python3 -I tools/check-privacy.py`, and commit, with no
  attribution. Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background, wait on their exact PID, and keep working.

## When done

1. Write `.scratch/hair-leftovers/REPORT.md`: line 1 `ready <sha>` (or `blocked <sha>`); then each item's
   outcome with evidence, each change (file:line), the checks with numbers, the pictures, and the owner-check
   text (if any player-visible change).
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes (`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`).
4. Stop.
