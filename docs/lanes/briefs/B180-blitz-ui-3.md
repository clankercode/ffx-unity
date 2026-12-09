# B180 blitz-ui-3: pass targets, techniques, radar facing, the set-up menus

Owner bug reports (2026-12-09, build 104, a blitzball match in Luca `lchb08` and the team menus `bltz02`,
Remastered), read-only copies under `/data/projects/ffx-unity/.scratch/owner-2026-12-09/reports/`:
- `2026-12-09_1859_lchb08`: "When passing to someone, they should be highlighted on the minimap (blitzball)".
- `2026-12-09_1902_lchb08`: "When passing and shooting in blitzball, I'm not sure that we show the user's special
  moves, but we must! eg tidus here should have sphere shot and jecht shot i think."
- `2026-12-09_1904_lchb08`: "on the minimap (blitzball), players rotations are out of date sometimes. at start of
  match they face away from the middle, and when passing they should rotate (like they do in the base game)".
- `2026-12-09_1906_bltz02`: "this blitzball menu (set techs) doesn't show where the cursor is focused, so makes it
  quite hard to choose techinques".
- `2026-12-09_1907_bltz02`: "when hovering players on this screen (set mark), we should show their stats. also we
  should show their stats vs the opposing players (particularly endurance and attack) when selecting their mark".

The blitzball UI is B154 blitz-ui, B167 blitz-fixes, B175 blitz-radar-2 (native `blitz*.rs`, `Runtime/UI/Blitz*`).
B29: FFXU never writes game state; every pick is the game's own input.

## Do

1. **Pass target on the radar:** the player the game's pass cursor is on is highlighted on the radar while the pass
   menu is open (the game's own cursor, read natively).
2. **Techniques:** the pass and shoot menus list the player's techniques the game offers (Sphere Shot, Jecht Shot,
   ...) with their HP cost, greyed when the game greys them; check against the game's own menu rows for Tidus.
3. **Radar facing:** each player's arrow follows the game's facing every update, smoothly drawn; kickoff faces the
   way the game does; a pass turns the passer. Find why it lags (cached, read at the wrong time, the wrong angle).
4. **Set techs:** the focused row is clearly marked and follows the game's cursor (keys, pad, mouse hover).
5. **Set mark:** hovering a player shows his stats; while picking a mark, show the marker's stats against each
   opponent's (EN and AT at least), from the game's data.
6. Pictures of each at 16:9 and 21:9; a devsave with a match (B167 used one) and one with the team menu.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **The owner's reports** are read-only copies: read `report.md`, `snapshot.txt`, `screenshot.png`, `map.png` and
  `player-log-tail.txt`; never write into them. Their saves stay where they are: players use developer saves only.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-ui-3`).
    Headless runs are already muted: don't pass `--mute`.
  - Developer saves only (`--devsave=N`; `--battle=...` and `--warp`/room tools reach most places). Never use an
    owner save and never open `~/.config/unity3d/`.
  - While ffx-multiplayer holds x-boss, one FFXU player runs there at a time; use x-left then.
- **Processes:** never `pgrep -f` or `pkill -f`. Stop only the PIDs you recorded.
- **Game data:** nothing derived from the game goes into git; pictures stay in `.scratch/`.
- **The machine:** one Unity job at a time; check `free -g` first and wait while under 10 GB. Code must be
  IL2CPP-safe.
- **Commits:**
  - Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
    `unity/FFXUnity/Packages/`.
  - Then git add, `python3 -I tools/check-privacy.py`, and commit, with no attribution.
  - Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background and keep working.
- **Checks:** `tools/unity.sh check`; `tools/unity.sh test EditMode "<your filter>"` (test only what you touched,
  RULES); native lanes add `tools/native.sh clippy`, the native tests, build and `install-unity`;
  `tools/xleft.sh sweep 7 15 27`; cost (main-thread work, render thread, GPU: mean + p95) where you touch a hot path.
- Your EditMode filter: `Blitz`.

## When done

Write `.scratch/blitz-ui-3/REPORT.md`:
- line 1: `ready <sha>`;
- then per owner report: the cause, the fix (file:line) or why not, the before/after pictures' paths in `.scratch/`,
  the checks with numbers, the cost, and the owner-check text (what to try in the next build).

Commit it last with `git add -f`. Clean your run folders on both boxes
(`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), then stop.
