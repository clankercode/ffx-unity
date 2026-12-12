# B250 menu-polish: sphere grid, party list, world map and subtitle names (owner reports 2026-12-10, build 126)

Five owner bug reports about FFXU's own menus and text, build 126. Read-only copies (report.md, screenshot.png,
snapshot.txt) are in the main tree's `.scratch/owner-2026-12-13/reports/<name>/`. Read each `report.md` first. These are
FFXU's own UI (the game's Flash menus are recreated, not Iggy): keep them in FFXU's UI style, Lua first where the
screen is Lua (`docs/lanes/RULES.md`).

1. **Sphere grid: the selected character's stats** (`2026-12-10_1351_guad01`): "it'd be great if on the sphere grid we
   could show the stats for the currently selected character". Add a stats panel (HP, MP, Strength ... Luck, as the
   game's Status page lists them) for the character whose grid is open; it updates when a node is activated.
2. **Sphere grid: stale "empty node" hover** (`2026-12-10_1353_guad01`): "after mousing over an empty node, hovering
   a node with an unactivated thing can show 'empty node' hover instead of what it actually is. hovering some other
   stuff and going back to it seems to fix it." A cached hover card is not refreshed when the hovered node changes to
   one of a different kind. Fix the cache key; add a test.
3. **The triangle menu's party list is ugly** (`2026-12-10_2347_guad00`): "the party list that appears (with gil and
   time), it's quite ugly. The party at least should be set out in a nice table, well formatted". Lay the party out
   as a table (name, level/SLv, HP, MP, status), aligned columns, with gil and play time in their own row. Work at 16:9,
   21:9 and 4:3.
4. **World map: text and map not aligned horizontally** (`2026-12-10_2351_kami00`, the world-map travel scene from
   Thunder Plains). The lead's look at the screenshot: the route of blue beads and the place names sit in the left
   two thirds over a wide background, and the place-name glyphs are offset from their beads. Find whether FFXU's
   widescreen fill (B11 viewport, B51 room-aspect, B120) shifts one layer and not the other; fix for every 2D scene
   with layered text. Check at 21:9 (the owner plays at 3440×1440) and 16:9.
5. **Subtitle speaker names apart from the text, with styles** (`2026-12-10_2335_ikai06`): "The name on subtitles
   ("Tit" in the screenshot) should be separated from the text when it exists. Subtitles without a name should be as
   they are, now. When there is a name, we should have a few stylized options to pick from." Show the speaker name
   separately (its own line, label or colour) and offer 3-4 styles in Settings (e.g. name above in a small caps
   tint; name left in a pill; name coloured per character; off = today's look), default to the first. Subtitles
   without a name unchanged. Classic subtitles (B216) follow the setting only if they show names today.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "<the filters you touched>"`.
- Live pictures on x-boss (hidden) or x-left of each item at 1920×1080 and 3440×1440-like 21:9, before/after.
- Menus open in the same time as before (B123 menu-open numbers), 0 B GC a frame while open.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/menu-polish tools/xleft.sh sweep 7 15 27` stays exact.
## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "IL2CPP-safe code", "test only what you touched", the frame-time rule,
  "Lua first, grow the API" for UI) and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/menu-polish`. Developer saves where they show the place (`--devsave=N`,
  `docs/dev-tools.md`). Where none does, the owner's read-only quick saves
  in the report folders may be copied only into your run folder on the box; delete them from both boxes when done.
  Never use `~/.config/unity3d/`. `--exclusive` runs last at most 300 s and are windowed only. Never touch windows
  on this machine's desktop.
- **Images:** don't open or read images. Judge from logs and numbers;
  list picture paths for the lead, who will look.
- **Processes:** never use `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded.
- **Game data:** nothing derived from the game goes into git; pictures and logs stay in `.scratch/menu-polish/`.
  The game folder, `upstream/` and ffx-rust are read-only. No GPL/LGPL code.
- **The machine:** one Unity job at a time. Check `free -g` first, and wait while it shows under 10 GB.
- **Commits:** restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, `python3 -I tools/check-privacy.py`, commit, with no attribution.
  Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background, wait on their exact PID, and keep working.

## When done

1. Write `.scratch/menu-polish/REPORT.md` (at most about 500 words, plus tables):
   line 1 `ready <sha>` (or `blocked <sha>`);
   per item: the cause, each change (file:line), the proof (numbers, log lines, picture paths); the tests and how each
   fails when its rule is broken; the checks with numbers; an owner-check text per item (what, where, which save).
   Items you could not fix: say why, and what would.
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes (`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), save
   copies included.
4. Stop, and reply with line 1 of REPORT.md.
