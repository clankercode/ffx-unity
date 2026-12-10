# B224 guad-candles: three flames on one candle in the mansion's Great Hall

Owner (2026-12-10 14:11, build 119, report `guad06` 1411): in the Guadosalam mansion's Great Hall (map 217
`guad06`, story 1118, event `gu/guad0601`), Remastered, "the candles in this room should have one small flame on
each candle, not 3x flames on one candle." The log shows 18 fires `guad06-fp*` made "Remastered fire
(source-catalogued), the game's card hidden". The catalogue lists the room as
`new FireRule("guad06", 0, FireType.Torch, expectedCount: 18)` (`Runtime/Look/Fire/FireCatalogue.cs:352`): torch
flames, not candle flames.

## Start from

`tools/wt.sh new guad-candles`. The owner's report folder (read-only) is
`/data/projects/ffx-unity/.scratch/owner-2026-12-10/reports/2026-12-10_1411_guad06/`: `report.md`,
`snapshot.txt`, `player-log-tail.txt`, `screenshot.png` (the owner's picture: look at it). The owner's save in
that room is copied into your worktree at `.scratch/guad-candles/saves/guad06-217` (git-ignored; it is the
report's `last-save/ffx_202`). Load it with `--loadpack=<path>`; copy it into your run folder for player runs,
delete it from both boxes when you clean up, and never commit it. Never open `~/.config/unity3d/` or use any other
owner save.

## Do

1. **Look first.** Take Classic and Remastered pictures of the candles in map 217 (and map 141, the same room
   earlier in the story) from the game's camera, close enough to count flames. How many of the game's own flame
   cards sit on each candle in Classic, and how many Remastered fires FFXU puts there?
2. **Find the cause.** Most likely the room is catalogued as Torch (big flames) and each Classic card of a
   candle cluster (several cards per candle, or one card per wick on a candelabra) gets its own fire. Check the
   detector's grouping (`FireDetector.cs`, `FireAnchor.cs`) and the catalogue rule.
3. **Fix the class.** One small candle flame per candle (or per wick, matching what Classic shows), in this room
   and any other room with the same pattern. Run the fire census (`FireCensusSelfTest`, `FireScreenCensus`) over
   the catalogued rooms and list every room whose fire count or type changes, with before/after pictures of the
   ones that change. Rooms that were right must stay as they are.
4. **Tests.** EditMode tests for the rule you change (catalogue entries, grouping).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Fire|IntroFire|TorchBob|<your filter>"`.
- `tools/xleft.sh sweep 7 15 27` stays exact.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **Pictures:** look at your own pictures and the owner's screenshot; put the before/after ones in your REPORT with paths.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/guad-candles`.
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

1. Write `.scratch/guad-candles/REPORT.md`: line 1 `ready <sha>` (or `blocked <sha>`); then the cause with
   evidence, each change (file:line), the before/after evidence, the census, the checks
   with numbers, and the owner-check text.
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes (`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), and
   confirm the save copies are gone.
4. Stop.
