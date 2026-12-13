# B294 dialogue-pages: the second page of a message box stays up until it is read

Owner bug reports (in-game report tool, builds 151-159, Remastered, mostly at 2×, Lua mod `encounters` on).
Read-only copies (report.md, screenshot.png, map.png, snapshot.txt, player-log-tail.txt) are in
`/data/projects/ffx-unity/.scratch/owner-2026-12-14/reports/<name>/`.

1. `2026-12-13_2214_nagi00` (Calm Lands, a cutscene at 2×): "Some dialogue, like this one, show half then when I
   confirm to continue it shows the next one briefly and closes it so it's only on screen for like 200ms so it can't
   be read".

## Do

1. **Reproduce.** A multi-page message box (the game shows half, waits for Confirm, then the rest) at 2× and at 1×.
   Find which path closes the second page early: FFXU's message skip (B98 `msg-skip`, `--msg-skip` rules), the Skip
   button, the speed's time stretch of the message timer, a Confirm held over into the next page (key repeat or our
   own tap), or the game's own auto-close for a voiced line whose voice ended while the first page waited.
   `player-log-tail.txt` and `snapshot.txt` in the report give the speed and the message state.
2. **Fix the class.** No message page may close in under the time a player can read it because of something FFXU
   adds (speed, taps, skip). A page the player opens with Confirm stays until the player confirms again or the game's
   own timing at ×1 would close it. Check every multi-page box type (voiced, unvoiced, with choices), at ×1, ×2 and ×4.
3. If the game itself closes it at ×1 (the line's voice ending), say so with the evidence; then make the second page
   wait for Confirm only when FFXU's speed is above ×1, and ask the lead before changing ×1 behaviour.

## Checks

- `tools/native.sh clippy` and `test` if you touch native; `tools/unity.sh check`;
  `tools/unity.sh test EditMode "MsgSkip|Message|Subtitle|GameSpeed"` (and any class you touch). A test for the rule
  (the second page's time on screen at 2× with one Confirm), failing without the change.
- Live: a developer save with a multi-page box (`docs/dev-tools.md` lists the saves; a Calm Lands or earlier one), at
  ×1 and ×2: log each page's open and close update and its seconds on screen, before and after.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/dialogue-pages tools/xleft.sh sweep 7 15 27` stays exact.

## Report

`.scratch/dialogue-pages/REPORT.md`:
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
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/dialogue-pages`.
  - Developer saves only. Never use `~/.config/unity3d/` or `.scratch/owner-*` saves.
  - `--exclusive` at most 300 s, windowed only. Never touch windows on this machine's desktop.
  - Make sure the player you test is built from your head (`xleft.sh sync`).
  - Clean both boxes after: `tools/xleft.sh --host x-left clean --all`, then `--host x-boss`.
- **Processes:** never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in
  the background; wait on their exact PID and keep working. Never end your turn to wait.
- **Game data:** nothing derived from the game goes into git; pictures and clips stay in `.scratch/dialogue-pages/`.
- Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`. Then `git add`, `python3 -I tools/check-privacy.py`, and commit with no attribution.
- If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
