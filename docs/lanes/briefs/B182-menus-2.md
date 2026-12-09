# B182 menus-2: sizes, wheel on sliders, remembered tabs, results and equip details

Owner bug reports (2026-12-09, build 104, Remastered), read-only copies under
`/data/projects/ffx-unity/.scratch/owner-2026-12-09/reports/`:
- `2026-12-09_1941_luca01` (Triangle menu, Abilities): "the abilities screen when a character has no abilities is
  larger than the screen when they do. it should be the same size."
- `2026-12-09_1944_luca06`: "scrolling the mouse on sliders in the UI should change them (scroll up to increase / go
  right)".
- `2026-12-09_1945_luca06`: "when loading back into settings menu, it doesn't remember what tab you were on, but it
  should."
- `2026-12-09_2235_mihn00` (battle results): "this screen (battle results) can be a bit framey at the start when
  being populated and S.Lv bars going up".
- `2026-12-09_2200_mihn00` (battle results): "when hovering a weapon that we won on the results screen, we should
  show it's abilities/properties. Also since there's room on the right of the name, we should show the character name
  for whom the weapon is for."
- `2026-12-09_2012_mihn00` (Equipment page): "The equip screen should show a 3d preview of the item (can fit it in on
  the lower right)".

Code: the Triangle menu pages (B150-B153, B162, B171), `OptionsPanel.cs` and the shared slider rows, the results
screen (B50 results-glass, B106, B107 drops-3d, B121 spoils-classic), gear compare (B80), the 3D spoil models (B107).

## Do

1. Abilities page: one size whatever the list holds (an empty list shows its message in the same frame).
2. Every slider in FFXU's UI: the mouse wheel over it steps it (up = increase/right), the same step as the arrow
   keys; fix it in the shared slider so all pages get it.
3. Settings remembers the last page/tab for the session (and across restarts if cheap); Esc menu and title both.
4. Results screen: find the frames over budget while it fills and the S.Lv bars rise (main-thread work, GC, UI
   rebuilds per frame) and make it smooth; numbers before/after (mean, p95, worst frame).
5. Results: hovering a won weapon shows its abilities and properties (the game's text), and the character it's for
   beside its name.
6. Equipment page: a 3D preview of the highlighted weapon or armour in the lower right (B107's spoil models, the
   character's weapon model), turning slowly, smooth; both looks.
7. Pictures before/after for each at 16:9 (and 21:9 for the layout ones).

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **The owner's reports** are read-only copies: read `report.md`, `snapshot.txt`, `screenshot.png`, `map.png` and
  `player-log-tail.txt`; never write into them. Their saves stay where they are: players use developer saves only.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/menus-2`).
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
- Your EditMode filter: `FieldMenu|Abilities|Options|Settings|Results|Spoils|Equipment|GearCompare`.

## When done

Write `.scratch/menus-2/REPORT.md`:
- line 1: `ready <sha>`;
- then per owner report: the cause, the fix (file:line) or why not, the before/after pictures' paths in `.scratch/`,
  the checks with numbers, the cost, and the owner-check text (what to try in the next build).

Commit it last with `git add -f`. Clean your run folders on both boxes
(`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), then stop.
