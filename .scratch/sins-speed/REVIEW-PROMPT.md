# Review and fix B351 sins-speed (Opus, high)

You own the independent review of lane B351 in `/data/projects/ffx-unity-wt/sins-speed` (branch
`lane/sins-speed`). The implementer reported `ready 7e0275708`; its report is `.scratch/sins-speed/REPORT.md`; the
brief is `docs/lanes/briefs/B351-sins-speed.md` (owner report 2211: game speed has no effect in the sins02 field).
The diff is `git diff ffxu-dev...7e0275708` (new `native/ffx-unity-core/src/speed_up.rs`, tests).

Claimed cause: the game's `Sg_CanSpeedUp` refuses more than one tick per update in some rooms while the player has
control; only the PC booster bypassed it; FFXU's game speed now answers yes above ×1 as the booster does.

## Do

1. Check the cause against the game's own code (read-only: the projects under `/data/projects/` the report cites).
   Is answering "yes" above ×1 exactly what the booster does, in every place the game asks, and nothing more?
2. Safety of the class: the report's census found 8 rooms refusing under player control and ~11 at story points
   (two level hashes unnamed: 6991, 1761). For each refusal kind, could running more ticks per update break the
   game there (timing mini-games, scripted sequences, input windows, blitzball, chocobo, lightning, cloister puzzles)?
   FFXU's own ×1 holds (minigames-1x, B170/B177) must still win: check the order of the checks.
3. At ×1 the game's answer must stand unchanged (sweep exact). `FFXU_SPEED_UP_REFUSALS=1` must restore the old
   behaviour exactly.
4. The log line: once per change, no per-tick allocation or log spam.
5. Fix what you find, each fix its own commit with a test that fails before it. Name the two unnamed hashes if you can.

## Checks

- `tools/native.sh clippy`, `tools/native.sh test linux`; `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Minigame|Speed|GameRate"`.
- Live on x-left with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sins-speed-review`, developer saves only: sins02 at
  ×1/×2/×4 (ticks per second), one of the story-point refusal rooms if a developer save reaches it, and one FFXU
  ×1-hold mini-game at ×2 (it must stay at ×1).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sins-speed-review tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Finish

Write `.scratch/sins-speed/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`), line 2
`reviewed head <sha>`, then findings, fixes with commits, checks, follow-ups and the owner-check line. Commit it last
(`git add -f` for REVIEW.md only), then send the lead REVIEW.md's first line and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Long jobs run in the background; wait on their exact PID and keep working.
- Players only through `tools/xleft.sh`; developer saves only; never `~/.config/unity3d/`; nothing derived from the
  game in git; clean the box after (`--host x-left clean --all`).
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded. No subagents.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
