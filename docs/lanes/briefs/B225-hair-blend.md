# B225 hair-blend: the back of Yuna's hair looks broken

Owner (2026-12-10 14:02, build 119, report `guad06` 1402): in the Guadosalam mansion's Great Hall (map 141
`guad06`), Remastered, Free camera behind Yuna, ×2 speed: "back of yuna's hair looks kinda f'd up". The lead
looked at the owner's screenshot. The back of her hair is a stack of hard-edged strand cards with dark wedge
gaps between the top layer and the one below, and the lower layer is much darker than the top. The cards
read as cut-out shapes, not hair.

## What we know

- The BACKLOG entry "Character `ALPHA_ENABLED` materials blend as the game does" (from B40, 2026-12-05) says:
  98 of 276 character materials carry `ALPHA_ENABLED`, hair cards for the whole party among them. The game draws
  them in its blended Transparent pass (SRC_ALPHA, INV_SRC_ALPHA, depth write, cut at `AlphaThreshold`). FFXU
  draws them opaque with the alpha test (`Runtime/ClassicMaterials.cs`, `StateOf`, `UsesAlphaTest`, ~43-190), and
  B40 blends only the 12 glass ones. That is the most likely cause of the hard edges.
- Other suspects for the dark layer and the gaps: B185 `hair` (hair sway in Remastered, `.scratch/landed/hair/`),
  B198 `hair-roots` (`.scratch/landed/hair-roots/`), B174 `backfaces` (face culling from the game's
  `DOUBLE_SIDED`), B124/B143 SSAO and normals on characters, and the high-detail field models (B116/B158/B194).
  Settle which of these each part of the picture comes from before you change anything.

## Start from

`tools/wt.sh new hair-blend`. The owner's report folder (read-only) is
`/data/projects/ffx-unity/.scratch/owner-2026-12-10/reports/2026-12-10_1402_guad06/`: `report.md`,
`snapshot.txt`, `player-log-tail.txt`, `screenshot.png`. Its quick save (Q-68, map 141) is copied into your
worktree at `.scratch/hair-blend/saves/guad06-q68` (git-ignored). Load it with `--loadpack=<path>`; copy it into
your run folder for player runs, delete it from both boxes when you clean up, and never commit it. Never open
`~/.config/unity3d/` or use any other owner save. Developer saves are fine for the rest of the party.

## Do

1. **Pictures first.** You can't open images: the lead looks at them. Take Classic and Remastered close-ups of
   Yuna's hair from behind and from the side in the owner's room (Free camera behind her, as in the report), with
   each suspect switched off in turn where a flag exists (sway, SSAO, high-detail models, culling). List every
   picture's path and what was switched in `.scratch/hair-blend/PICTURES.md`, then send the lead a one-line
   message that they are ready, and keep working on step 2 while you wait.
2. **Find the cause** from the material data (which of c002's materials are hair, their passes, blend, depth
   write, `AlphaThreshold`, texture alpha histogram) and from the lead's reading of the pictures.
3. **Fix the class.** Every party member's (and every character's) `ALPHA_ENABLED` hair cards draw as the game
   draws them: blended over what is behind, depth write and the cut as the game sets them, in a stable order
   within the model (hair over hair must not flicker or swap as the camera turns). Classic must match the game;
   Remastered keeps its extra effects but must not darken or cut the hair. Check that shadows, SSAO, outlines,
   see-through circles, portraits and the menus' 3D previews still treat the hair right.
4. **Census.** List every character material whose drawing changes (model, material, before/after state), and
   take before/after close-ups of the party (Tidus, Yuna, Wakka, Lulu, Kimahri, Auron, Rikku) and two or three
   fiends with `ALPHA_ENABLED` materials, both looks. Add them to PICTURES.md for the lead.
5. **Tests.** EditMode tests for the material state rule (which materials blend, their pass state, the order).
6. **Cost.** Main thread and GPU before/after in a room with the whole party (mean and p95).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "ClassicMaterials|Material|Hair|<your filter>"`.
- `tools/xleft.sh sweep 7 15 27` stays exact (map/update); if the picture difference moves, say by how much and
  why.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **Pictures:** you can't open images. Write paths and what each shows; the lead judges them.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hair-blend`.
  `--exclusive` runs at most 300 s. Never touch windows on this machine's desktop. While ffx-multiplayer holds
  x-boss, one FFXU player runs there at a time; use x-left then.
- **Processes:** never `pgrep -f` or `pkill -f`. Stop only the PIDs you recorded.
- **Game data:** nothing derived from the game goes into git. The game folder, `upstream/` and ffx-rust are
  read-only. No GPL/LGPL code.
- **The machine:** one Unity job at a time; check `free -g` first and wait while under 10 GB. `tools/unity.sh`
  takes one machine-wide lock: never launch or close the Unity editor directly.
- **Commits:** restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/` first; then git add, `python3 -I tools/check-privacy.py`, and commit, with no
  attribution. Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background, wait on their exact PID, and keep working.

## When done

1. Write `.scratch/hair-blend/REPORT.md`: line 1 `ready <sha>` (or `blocked <sha>`); then the cause with
   evidence, each change (file:line), the census, the checks with numbers, the cost, and the owner-check text.
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes (`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), and
   confirm the save copies are gone.
4. Stop.
