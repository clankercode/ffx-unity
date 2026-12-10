# B227 hair-sway-seam: the seam at the back of the high-detail hair with sway on

From B225 `hair-blend` (landed e4bc37f1, owner check 215). With Remastered hair sway on, the high-detail Yuna
(c102) shows a horizontal seam across the back of her hair; with sway off it is gone. The lead saw it in the B225
pictures (`.scratch/landed/hair-blend/sheets/`, the HD rows with sway on). BACKLOG entry "HD hair sway seam at the
back of the head (from B225, 2026-12-11)" has the measurements: c102 has 53 cards; the two cap cards over the back
of the skull swing at their lower edge (weights 0.37 and 0.86 in their lowest quarter), while the long strands
under them (cards 20-22) are rooted on the nape (weight 0 at the top), so the cap's edge leaves them. Tried and
dropped by B225: "a root end under another card follows that card" (it inflated to full swing through the crown).

Two more B225 follow-ups belong here:
- **Hair shades the hair:** cards cast shadows again, so the lower hair takes the cap's shadow (6/255).
- **Dark first frames:** with sway on, the first ~15 frames after a camera cut are about 15 % darker in the
  close-up than without the B225 change (frame 0 luma 40.0 vs 47.5; same from frame 15). Cause not found.

## Start from

`tools/wt.sh new hair-sway-seam`. Code: `Runtime/Look/Hair/` (`PartyHairMeshPrep.cs` has `AnalyzeStrands`,
`PartyHairRuntime.cs`, `PartyHairProfile.cs`); B185 `hair` and B198 `hair-roots` (`.scratch/landed/hair*`).
The close-up camera: `PoseSelfTest` with `--pose-closeup-turn=0 --pose-closeup-lift=50` is the owner's view from
behind and above (B225's review fixed its facing; `t000` is behind). Use developer saves; the lane may use the
owner's guad06 quick save only if a developer save can't show Yuna in HD: ask the lead first.

## Do

1. **Pictures first.** Behind-and-above close-ups of HD Yuna, sway on and off, and a short clip (frames 0-60
   after the cut) at ×1. List them in `.scratch/hair-sway-seam/PICTURES.md` with what each shows; the lead
   judges them. Keep working while you wait.
2. **The seam.** Try the two directions in the BACKLOG entry with pictures after each: (a) a card may not swing
   more than what lies under it (damp the cap's edge to the strands there); (b) a card's swing follows its
   stand-off from the skull. Fix the class: every HD party model, not just c102; census which cards change.
   The fringe must keep moving (B198's fringe tests).
3. **The dark first frames.** Find the cause (sway's first-frame state? shadow map? the blended queue?) and fix it.
4. **Hair shades hair.** Report whether stopping hair-only cards from casting (using the strand data, which knows
   hair) keeps ground shadows and removes the 6/255; do it if it does.
5. Tests for the swing rule and the census.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Hair|PartyHair|HairBlend|ClassicMaterials"`.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hair-sway-seam tools/xleft.sh sweep 7 15 27` stays exact.
- Cost: main thread with the whole party, mean and p95, before/after.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **Pictures:** you can't open images. Write paths and what each shows; the lead judges them. If the lead's
  reading doesn't reach you by message, look for `.scratch/hair-sway-seam/LEAD-READING.md` in this worktree.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hair-sway-seam`.
  `--exclusive` runs at most 300 s. Never touch windows on this machine's desktop. While ffx-multiplayer holds
  x-boss, one FFXU player runs there at a time. `tools/unity.sh quickbuild` only compiles: build a full player
  for every "after" picture.
- **Processes:** never `pgrep -f` or `pkill -f`. Stop only the PIDs you recorded; wait on exact PIDs.
- **Game data:** nothing derived from the game goes into git. The game folder, `upstream/` and ffx-rust are
  read-only. No GPL/LGPL code. Never open `~/.config/unity3d/`.
- **The machine:** one Unity job at a time; check `free -g` first and wait while under 10 GB.
- **Commits:** restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/` first; then git add, `python3 -I tools/check-privacy.py`, and commit, with no
  attribution. Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background, wait on their exact PID, and keep working.

## When done

1. Write `.scratch/hair-sway-seam/REPORT.md`: line 1 `ready <sha>` (or `blocked <sha>`); then the cause of each
   part with evidence, each change (file:line), the census, the checks with numbers, the cost, the owner-check text.
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes, and confirm any save copies are gone.
4. Send the lead a 3-line summary and stop.
