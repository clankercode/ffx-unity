# B293 menu-lines: Triangle menu headers stay on one line; arrow keys follow our layout

Owner bug reports (in-game report tool, builds 151-159, Remastered, mostly at 2×, Lua mod `encounters` on).
Read-only copies (report.md, screenshot.png, map.png, snapshot.txt, player-log-tail.txt) are in
`/data/projects/ffx-unity/.scratch/owner-2026-12-14/reports/<name>/`.

1. `2026-12-13_1750_bika01` and `2026-12-13_1751_bika01` (Triangle menu): "the list/buttons of chracters at top of
   screen, and also the count of spheres on the top right, they've both been split over 2 lines (but should always
   be on 1 line)" / "it happens on wider aspects (ironically, since there's more horizontal space the wider it is)".
2. `2026-12-13_2124_stbv01`: "at aspects > 16:9 (or maybe the breakpoint is a bit after that), the list of characters
   at the top should never split over 2 lines".
3. `2026-12-13_1745_bika01` (Overdrive mode page): "navigating the overdrive set mode menu is weird with arrow keys,
   probably because we don't have the same layout as the base game, so sometimes you have to go right to go down one
   (eg from stoic here, right goes to comrade, adn down goes to slayer, even tho both are 'down' from stoic on our
   menu)".

## Do

1. **One line at every aspect (1, 2).** Find why the member tabs and the sphere count wrap on wide windows (the
   panel's scale mode against height, `InterfaceScale.FitPanel`, B280 `ui-scale-2`'s changes: merge `ffxu-dev`
   first). Fix the class: no header row of the Triangle menu pages (member tabs, counts, titles) may wrap at 4:3,
   16:9, 21:9 or 32:9, at Interface scale 30%-200%; shrink or drop spacing before wrapping. Add a layout test that
   lays the header out at those sizes and fails on a second line.
2. **Arrow keys follow our layout (3).** On FFXU's Overdrive mode page (`UI/FieldMenu/OverdrivePage.cs`,
   `MenuListWindow.cs`), up/down/left/right must move to the row drawn in that direction, not the game's grid order.
   Fix the class: every FFXU list that redraws a game grid in another shape gets its moves from our layout (one helper,
   e.g. nearest row in the pressed direction), with a test for each such page.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "FieldMenu|Overdrive|InterfaceScale|MenuList"` (and any class
  you touch). Tests each failing without its change.
- Pictures of the Triangle menu at 16:9, 21:9 and 32:9 (developer save with a full party), both looks, and of the
  Overdrive page; look at them yourself. A live arrow-key walk of the Overdrive page logging each move.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/menu-lines tools/xleft.sh sweep 7 15 27` stays exact.

## Report

`.scratch/menu-lines/REPORT.md`:
- line 1 is `ready <sha>` or `blocked <sha>`;
- per report: the cause, the change, the class it covers (every room/fight, not just this one), before/after;
- the tests (each failing without its change), the pictures you looked at, the cost, the sweep;
- an owner-check text per item.

Commit it with `git add -f` (`.scratch/` is ignored), last, and stop.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "IL2CPP-safe code", "test only what you touched", "all 3D animation
  smooth", "Lua first") and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **The owner's reports** are read-only: read `report.md`, `screenshot.png`, `map.png`, `snapshot.txt` and
  `player-log-tail.txt`. Never load or copy their `last-save/`; reproduce on developer saves (`docs/dev-tools.md`) or
  warps. If no developer save reaches the place, say so in the report and test the rule by tests.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/menu-lines`.
  - Developer saves only. Never use `~/.config/unity3d/` or `.scratch/owner-*` saves.
  - `--exclusive` at most 300 s, windowed only. Never touch windows on this machine's desktop.
  - Make sure the player you test is built from your head (`xleft.sh sync`).
  - Clean both boxes after: `tools/xleft.sh --host x-left clean --all`, then `--host x-boss`.
- **Processes:** never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in
  the background; wait on their exact PID and keep working. Never end your turn to wait.
- **Game data:** nothing derived from the game goes into git; pictures and clips stay in `.scratch/menu-lines/`.
- Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`. Then `git add`, `python3 -I tools/check-privacy.py`, and commit with no attribution.
- If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
