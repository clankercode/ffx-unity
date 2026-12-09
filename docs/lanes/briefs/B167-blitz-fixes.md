# B167 blitz-fixes: the blitzball leftovers after part 2

Blitzball is the owner's top priority ("It's blocking my main playthrough"). Part 2 (B154 `blitz-ui`, landed
bbf5745c, owner check 153) gave the match a map of the pool and free-text names. Its review (Opus high,
`.scratch/landed/blitz-ui/REVIEW.md` in the main tree) and the lane's report left these. Read both first, then the
B154 brief `docs/lanes/briefs/B154-blitz-ui.md` and the "Blitzball you can play" entry in `docs/lanes/BACKLOG.md`.

## What to fix

1. **Halftime set-up menu (room 347):** the rows don't line up with the Lv column (row pitch). Make every row of
   every column sit on the game's own row, at 16:9, 4:3, 21:9 and 1440p, in both looks.
2. **Results screen (room 212):** the score digits overlap the team names. Put them where the game puts them.
3. **The self-test recipe:** B163 drops the match to ×1, so the devsave 24 recipe in `docs/dev-tools.md` (the
   "Blitzball" section) times out mid first half. Add `--blitz-match-speed=4` (or whatever the self-test now needs)
   and prove the recipe as written passes, end to end, in one run.
4. **The story walk from devsave 28** stops about 20 units short of the lchb13 trigger (worker 33). Find why (a
   click-to-move stop, a wrong point, a blocked walk mesh) and make the recipe reach the trigger.
5. **A native size assert:** add a `size_of` test in `native/ffx-unity-core/src/abi/blitz.rs` for the 384-byte
   FXBZ record (and a C# `Marshal.SizeOf` test if one is missing).
6. **Bare Japanese names in Remastered:** at 16:9 "グラーブ" touches the first HP digit (the game's own spacing). In
   Remastered only, add a small gap if it can be done without moving the name off its stat row; Classic stays as
   the game draws it.

Fix the class, not the instance: if a row-pitch or anchor bug comes from a shared rule, fix the rule for every
blitzball window and say which others it touched.

## Checks

- Native: `tools/native.sh clippy`, `build`, `install-unity`, `test`. Unity: `tools/unity.sh check` and
  `tools/unity.sh test EditMode "Blitz|MessageView|MessageText|ClickToMove|Minigame"`. Add a test for each fix.
- Live on x-boss: the devsave 24 recipe as written (both looks), with pictures of the halftime set-up menu and the
  results screen at 16:9, 4:3, 21:9 and 1440p; the devsave 28 story recipe reaching the match.
- `tools/xleft.sh sweep 7 15 27` exact.

## Rules

Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules). Work only in this
worktree; never edit the main tree; never push; never run `tools/wt.sh land`. Players only through `tools/xleft.sh`
with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-fixes`), `--mute`, developer saves only
(never an owner save, never `~/.config/unity3d/`). Never `pgrep -f`/`pkill -f`; stop only PIDs you recorded. Nothing
derived from the game in git (pictures stay in `.scratch/`). One Unity job at a time; check `free -g` first.
IL2CPP-safe code. Restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
`unity/FFXUnity/Packages/` before each commit. Commit: git add, `python3 -I tools/check-privacy.py`, commit, no
attribution.

## When done

Write `.scratch/blitz-fixes/REPORT.md` with line 1 `ready <sha>`, then each fix with file:line, the checks with
numbers and the pictures' paths, and anything left. Commit it with `git add -f` last, clean your run folders on both
boxes, and send the lead (team-lead) line 1 and a five-line summary.
