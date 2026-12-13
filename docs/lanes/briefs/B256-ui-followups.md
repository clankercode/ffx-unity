# B256 ui-followups: small menu and text follow-ups from B248 and B250

Four small follow-ups left by recent reviews. Each needs a cause, a fix for the class, a test that fails without
the fix, and a picture before and after where the fix is visible.

1. **Place-name pill language (B248 follow-up f).** In B248's review run, which was in English, the place-name pill
   in the Thunder Plains showed Japanese (雷平原・南部). Find where the pill gets its text and its language, and why
   it differs from the run's language. Fix it for every place name, not only this one. The game's language setting
   and FFXU's text language must agree. Check an English and a Japanese run.
2. **Sphere grid stats row at 4:3 (B250 follow-up a).** At 4:3 the game's own "[V] status" hint window overlaps the
   right end of FFXU's grid stats row. Lay the row out so it stays clear of that hint at every aspect (4:3, 16:9,
   21:9). Use the hint's real rect, or the layout rule the game uses for it; don't hard-code a 4:3 offset.
3. **Grid stats are base values (B250 follow-up b).** The row shows saved base stats without equipment bonuses.
   Either add the bonuses (as the game's own status screen shows them) or label the row clearly as base. Pick the
   one that matches the game's own sphere grid screen, and say why.
4. **MessageView.cs line lengths (B250 follow-up d).** Wrap the lines over 120 characters. Change no behaviour.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "<the filters you touched>"`.
- Pictures: the pill (EN and JP), and the grid row at 4:3, 16:9 and 21:9, before and after. Use developer saves with
  the sphere grid open (see `docs/dev-tools.md` for the self-tests that open it).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ui-followups tools/xleft.sh sweep 7 15 27` stays exact.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "IL2CPP-safe code", "test only what you touched") and
  `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ui-followups`. Developer
  saves only. Never use `~/.config/unity3d/`. `--exclusive` runs last at most 300 s and are windowed only. Never
  touch windows on this machine's desktop. Make sure the player you test is built from your head (`xleft.sh sync`).
- **Processes:** never use `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded.
- **Game data:** nothing derived from the game goes into git; pictures and logs stay in `.scratch/ui-followups/`.
  The game folder, `upstream/` and ffx-rust are read-only. No GPL/LGPL code.
- **The machine:** one Unity job at a time. Check `free -g` first, and wait while it shows under 10 GB.
- **Commits:** restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, `python3 -I tools/check-privacy.py`, commit, with no attribution.
  Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting or end your turn to wait. Run them in the background, wait on their exact PID,
  and keep working.

## When done

1. Write `.scratch/ui-followups/REPORT.md` (at most about 500 words): line 1 `ready <sha>` (or `blocked <sha>`);
   each item's cause, fix (file:line), test and how it fails without the fix; the pictures; the checks with numbers;
   an owner-check line.
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes (`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`).
4. Stop.
