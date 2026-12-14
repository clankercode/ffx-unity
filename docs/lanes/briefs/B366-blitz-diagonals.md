# B366 blitz-diagonals: diagonal input moves at 45° on the blitzball radar

Owner report 2026-12-14 17:28 (`lchb08`, a blitzball match; text only:
`/data/projects/ffx-unity/.scratch/owner-2026-12-14-e/reports/2026-12-14_1728_lchb08/report.md`): "are the blitzball
controls relative to the camera? left+down or left+up consistently give me weird directions instead of 45 degrees on
the minimap."

## What is known

- FFXU's radar: `Runtime/UI/Blitz/BlitzRadar.cs` + `BlitzState.cs` (B154, B167, B175, B180, B362). B175 fixed the
  radar's goal axis and mirroring; the radar may still be drawn in a frame that differs from the one the game moves
  the player in.
- The game turns stick input into a swim direction, probably relative to its blitz camera (find where, read-only:
  `upstream/ffx-rust`, the ff33 notes, `/data/projects/ffx-*`). Keyboard input reaches the game through
  `GameInput` as a pad stick value: check what a keyboard diagonal sends (full 1,1 or normalised), and what the game
  then does with it.

## Do

1. Find the cause and say which of these it is, with evidence (logged numbers, not guesses):
   a. the game's own behaviour (camera-relative swimming, as the original) — then the radar must show it honestly;
   b. FFXU's keyboard/pad mapping (a diagonal sent wrong, or one axis dropped or clamped);
   c. the radar's frame (rotation/mirroring of the player's heading arrow or dots versus the pool's axes).
2. Fix what is FFXU's (b or c), with EditMode tests that fail first. If it is (a), do not change the game's rules:
   make the radar's heading arrow show the true swim direction, and write it in the report so the lead can tell the
   owner; offer an opt-in "radar follows camera" or "pool-relative controls" only as a proposal in the report.
3. Live run on a developer save with a blitzball match (`--blitz-exhibition` from B362, or an existing self-test):
   hold each of the 8 directions on keyboard and on a pad for 1 s and log input sent, the player's heading from the
   game, and the radar arrow angle. Before and after.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Blitz|GameInput|Pad"`; native checks only if native changed.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-diagonals` (developer saves only).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-diagonals tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Not this lane

- Blitzball rules, AI, or the radar's look beyond the heading direction.
