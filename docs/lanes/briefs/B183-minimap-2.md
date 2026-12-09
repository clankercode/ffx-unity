# B183 minimap-2: the party arrow, the big map and bug reports, the legend

Owner bug reports (2026-12-09, build 104, Remastered), read-only copies under
`/data/projects/ffx-unity/.scratch/owner-2026-12-09/reports/`:
- `2026-12-09_1937_lchb18` (Luca, the bridge): "at times like this, there would normally be a red arrow on the
  minimap directing me to my party members, but we never added that. Please add it."
- `2026-12-09_2016_mihn00` (Mi'ihen): "bug reports don't work when minimap is enlarged. also red dots aren't shown in
  legend."

Code: the map and minimap (B12 map, B58 map-chests, B96 minimap-kilika, `Runtime/UI/Map*`), the bug report box
(B111 pause-info, B129, B135, B140: Insert opens it, Ctrl+Enter files).

## Do

1. **The red arrow:** the game shows a red arrow on its minimap pointing to where the story wants you to go (in Luca,
   to the party). Find what the game reads for it (a destination marker in the room/event data or a story flag) and
   draw it on FFXU's minimap and the enlarged map, pointing the same way as the game's at the same moments. Census:
   list the rooms and story points where the game shows it.
2. **Bug reports with the map enlarged:** Insert must open the bug report box (and Ctrl+Enter file it) whatever map
   size; find what eats the key or hides the box (input focus, layer order) and fix it for every overlay that can
   be open (the map, the room graph, menus): a self-test that opens each and files a report.
3. **Legend:** every marker kind drawn on the map (the red dots too: find what they are) appears in the legend.
4. Pictures: Luca bridge with the arrow (a devsave near there), Mi'ihen enlarged map with the legend.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **The owner's reports** are read-only copies: read `report.md`, `snapshot.txt`, `screenshot.png`, `map.png` and
  `player-log-tail.txt`; never write into them. Their saves stay where they are: players use developer saves only.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/minimap-2`).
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
- Your EditMode filter: `Map|Minimap|BugReport|PauseInfo`.

## When done

Write `.scratch/minimap-2/REPORT.md`:
- line 1: `ready <sha>`;
- then per owner report: the cause, the fix (file:line) or why not, the before/after pictures' paths in `.scratch/`,
  the checks with numbers, the cost, and the owner-check text (what to try in the next build).

Commit it last with `git add -f`. Clean your run folders on both boxes
(`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), then stop.
