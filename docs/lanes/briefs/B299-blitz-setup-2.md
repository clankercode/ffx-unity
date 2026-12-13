# B299 blitz-setup-2: the blitzball set-up screens: selected colours, alignment, the mark table's place

Owner bug reports (in-game report tool, build 156, Remastered, map 347 `bltz02`, the blitzball set-up screens).
Read-only copies are in `/data/projects/ffx-unity/.scratch/owner-2026-12-14/reports/<name>/`.

1. `2026-12-13_2221_bltz02`: "some of the players here should not be marked as selected (colored), like jumal and
   jassu. zev is correctly marked available (white). note the positions on the RHS show which players are already
   selected. also note the alignment is off."
2. `2026-12-13_2219_bltz02`: "the subtitles here aren't aligned, maybe because they are scaled down? they should be
   aligned properly by default".
3. `2026-12-13_2225_bltz02`: "when choosing marks, it's very often for techcopy so the comparison table we have should
   be like in the bottom right quadrant so it doesn't overlap anything important. also 'set mark' text probably not
   aligned properly."

## Do

1. **Selected colours (1).** Look at the picture first. Find which game state FFXU reads to colour a player as
   selected/available on the player list, and why Jumal and Jassu read as selected when the formation on the right
   does not hold them. Use the game's own rule (the same data that fills the right-hand positions), not a name list.
   Check every list that shows the same colouring (set-up, substitutions, the reserve list).
2. **Alignment (1, 2, 3).** Find what is misaligned in each picture: the list columns, the window text ("subtitles"
   on these screens are the game's message windows), "Set Mark". Say whether it comes from Interface scale /
   Subtitle size (B280, B282), a fixed offset that assumes 100%, or the game's own layout drawn at another size; fix
   it so it lines up at the default sizes and at 50%/150%. Class: every FFXU blitz page (B154, B175, B180, B283) with
   the same cause.
3. **Mark comparison table (3).** Move the mark/Tech Copy comparison table into the bottom-right quadrant so it covers
   nothing the player needs (names, the mark list, the Set Mark prompt); keep it readable at 4:3 and 21:9.
4. Earlier lanes to read: B154 blitz-ui, B167 blitz-fixes, B175 blitz-radar-2, B180 blitz-ui-3, B283 blitz-techcopy,
   B280 interface scale, B282 subtitle size (their briefs in `docs/lanes/briefs/`, evidence in
   `/data/projects/ffx-unity/.scratch/landed/<lane>/`).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Blitz|Subtitle|UiScale|Message"` (and classes you touch).
  Tests for each fix, each failing without its change; one mutation you run yourself. Native: after any native
  change `tools/native.sh clippy`, `test`, `install-unity`.
- Live, pictures you look at yourself: the set-up screen with a formation that leaves some players out (both looks),
  the window text, the mark screen with the table; at Interface scale 100% and one other size.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-setup-2 tools/xleft.sh sweep 7 15 27` stays exact.

## Report

`.scratch/blitz-setup-2/REPORT.md`: line 1 `ready <sha>` or `blocked <sha>`; per report the cause, the change, the
class it covers, before/after pictures; tests, sweep; follow-ups; an owner-check text per item. Commit it with
`git add -f` (`.scratch/` is ignored), last, and stop. Don't start your own independent review: the lead starts it.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **The owner's reports** are read-only: read `report.md`, `screenshot.png`, `map.png`, `snapshot.txt` and
  `player-log-tail.txt`. Never load or copy their `last-save/`; reproduce on developer saves or warps. If no
  developer save reaches the place, say so in the report and use a warp.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-setup-2`. Developer
  saves only; never `~/.config/unity3d/`. `--exclusive` at most 300 s, windowed. Never touch windows on this
  machine's desktop. Build the player from your head (`xleft.sh sync`); after any native change
  `tools/native.sh install-unity` first. Clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git (no game art or text; names come from the game at run time). The game
  folder, `upstream/` and ffx-rust are read-only. No GPL/LGPL.
- Processes: never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in the
  background; wait on their exact PID and keep working. Never end your turn to wait.
- Before each commit restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, `python3 -I tools/check-privacy.py`, commit with no attribution. If
  `ffxu-dev` moves, merge it, keeping both sides of a conflict.
