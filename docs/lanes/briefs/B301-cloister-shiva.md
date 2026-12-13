# B301 cloister-shiva: the Macalania cloister skip after the Seymour fight

Owner bug report (in-game report tool, build 159, Remastered). Read-only copy in
`/data/projects/ffx-unity/.scratch/owner-2026-12-14/reports/<name>/`.

- `2026-12-14_0045_mcyt05` (Macalania Trials, map 239, field): "macalania cloister skip i got to activate once (on a
  save where i already had destruction sphere), but if i try it from a save before seymour and fight him, get shiva,
  and then come out, i don't get a skip prompt."

B268 (landed in 159) changed when the cloister skip is offered; this report is on that code. B33 cloister-skip, B38
cloister-all and B139 cloister-stuck are the earlier lanes (BACKLOG and `.scratch/landed/<lane>/`).

## Do

1. **Find the rule that refuses it.** Read how the skip decides it may be offered at the Macalania cloister (story
   progress, room, entry point, the "trial not finished" and "Destruction Sphere" state). Walk the owner's path:
   before Seymour → the fight → Shiva → the cloister. Name the state that differs from the save where it worked
   (story counter, a flag set only on a fresh load, an entry the rule doesn't know, a cache filled before the fight).
2. **Fix the class.** The offer must follow the game's live state at the moment you enter the trial, whatever path
   led there (fresh load, after a battle, after a cutscene, after F7), for every cloister, not only Macalania. Add a
   census or table test over each cloister's entry states.
3. If the rule is right and the game really is in a state where no skip should be offered, say so with the evidence.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Cloister"` (and any class you touch);
  `tools/native.sh clippy` and `test` if you touch native. Tests for the path that failed, each failing without its
  change.
- Live: the Macalania path on a developer save before Seymour (or the nearest one; say which), through the fight to
  the trial; the prompt appears; pictures you look at yourself. The existing cloister self-tests still pass.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/cloister-shiva tools/xleft.sh sweep 7 15 27` stays exact.

## Report

`.scratch/cloister-shiva/REPORT.md`:
- line 1 is `ready <sha>` or `blocked <sha>`;
- the cause, the change, the class it covers, pictures;
- the cloister entry-state table;
- the tests (each failing without its change), the cost, the sweep;
- an owner-check text per item.

Commit it with `git add -f` (`.scratch/` is ignored), last, and stop.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "IL2CPP-safe code", "test only what you touched", "all 3D animation
  smooth") and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **The owner's reports** are read-only: read `report.md`, `screenshot.png`, `map.png`, `snapshot.txt` and
  `player-log-tail.txt`. Never load or copy their `last-save/`; reproduce on developer saves or warps. If no
  developer save reaches the place, say so in the report and use a warp.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/cloister-shiva`.
  - Developer saves only. Never use `~/.config/unity3d/` or `.scratch/owner-*` saves.
  - `--exclusive` at most 300 s, windowed only. Never touch windows on this machine's desktop.
  - Make sure the player you test is built from your head (`xleft.sh sync`), and after any native change run
    `tools/native.sh install-unity` first (a stale plug-in silently lacks new entry points).
  - Clean both boxes after: `tools/xleft.sh --host x-left clean --all`, then `--host x-boss`.
- **Processes:** never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in
  the background; wait on their exact PID and keep working. Never end your turn to wait.
- **Game data:** nothing derived from the game goes into git; pictures and clips stay in `.scratch/cloister-shiva/`.
- Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`. Then `git add`, `python3 -I tools/check-privacy.py`, and commit with no attribution.
- If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
