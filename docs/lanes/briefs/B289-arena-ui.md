# B289 arena-ui: the Monster Arena's screens work and can be seen

Owner request (2026-12-14): "the monster arena UI works as expected and is visible".

The Monster Arena (Calm Lands, the arena keeper) has the game's own screens: the capture list, the training
(Area / Species Conquest, Original) battles, and the shop. Some of the remaster's screens are Flash (Iggy) movies,
which FFXU does not draw; FFXU recreates them in its own UI (`Runtime/UI/FlashScreens.cs`, the save screens, the shop
of lane B102, the Triangle pages). Find out which arena screens draw today and which come up blank or broken.

## Do

1. **Survey.** Reach the arena keeper on a developer save or by room warp (`~` › Room graph, lanes B64/B66; the
   arena's unlock flag is `SaveFields.ProgressionFlagsMonsterArenaUnlockQuest`). Open every screen he offers. For
   each: drawn by the game, a Flash movie FFXU must draw, or another path. Pictures of each in both looks (F7).
2. **Make each one work.** Draw the missing screens in FFXU's own UI, in the style of the shop (B102) and the
   Triangle pages, reading the game's state and handing input back the way those do. Controls: keyboard, mouse and
   pad, as every FFXU menu. Text from the game's own strings (never copied into git).
3. **Captures and counts.** The capture screen shows each fiend's count (x/10) as the game keeps it. Read the counts
   from the save the way the game does, with a native reader and tests (`native/ffx-unity-core`), so B291
   capture-helper can use the same reader: name it plainly and document it.
4. If a screen needs something only a real save has (unlocks, a full capture list), say so in the report and give an
   owner-check text; don't use the owner's saves unless the lead names one.

## Checks

- `tools/native.sh clippy`, `tools/native.sh test` if native changed; `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Arena|Shop|FlashScreens|<your tests>"`.
- Live on x-boss or x-left: each screen opened, used and closed, both looks; pictures you looked at yourself.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/arena-ui tools/xleft.sh sweep 7 15 27` stays exact.

## Report

`.scratch/arena-ui/REPORT.md`: line 1 `ready <sha>` or `blocked <sha>`; the survey table, each change and its
test (failing without it), the pictures, the sweep, an owner-check text. Commit it with `git add -f` last, and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Players only through `tools/xleft.sh` with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/arena-ui`; developer saves only
  (never `~/.config/unity3d/` or `.scratch/owner-*`); `--exclusive` at most 300 s, windowed; never touch windows on
  this machine's desktop; player built from your head (`xleft.sh sync`); clean both boxes after
  (`--host x-left clean --all`, then `--host x-boss`).
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started. Long jobs in the background; never end your
  turn to wait.
- Nothing derived from the game in git. `upstream/`, ffx-rust and the game folder are read-only. No GPL/LGPL.
- Before each commit restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, `python3 -I tools/check-privacy.py`, commit with no attribution.
- If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
