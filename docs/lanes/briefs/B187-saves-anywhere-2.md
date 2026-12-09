# B187 saves-anywhere-2: Anywhere saves: newest first, and Classic saves after an Anywhere load

Owner bug report (2026-12-10, build 105, Mi'ihen, Remastered), read-only copy:
`/data/projects/ffx-unity/.scratch/owner-2026-12-10/reports/2026-12-10_0019_mihn08/`: "saves > anywhere tab does not
sort by most recent (but should). older quicksaves appear
above newer slot saves. also a related problem: once i load a save from 'Anywhere', I can't choose to save it as a
classic save anymore, even from a save sphere."

Code: the saves menu (`Runtime/UI/SaveLoadView.cs` and the Esc menu's saves page), save-anywhere (B14), quick names
(B103), load-anywhere (B148), display saves.

## Do

1. **Order:** every list in the Anywhere tab is newest first by the time the save was written (quick saves, slot
   saves and autosaves mixed by time, not grouped by kind); ties broken stably. Check the other tabs' orders too and
   make them follow one rule.
2. **Classic saves after an Anywhere load:** find why a game loaded from an Anywhere save can no longer make a game
   save (from a save sphere or the Esc menu). Fix the cause so every save kind works after any load (title load,
   Anywhere load, quick load, load-anywhere in battle), and check the reverse.
3. Tests for the order and for each load → save path.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Save|Load|Quick"`.
- A live x-boss run: devsave, Anywhere save, load it, walk to a save sphere and make a game save.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **The owner's reports** are read-only copies: read `report.md`, `snapshot.txt`, `screenshot.png`, `map.png` and
  `player-log-tail.txt`; never write into them. Their saves stay where they are: players use developer saves only.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/saves-anywhere-2`).
    Headless runs are already muted: don't pass `--mute`. `--exclusive` runs at most 300 s.
  - Developer saves only (`--devsave=N`; `--battle=...` and `--warp`/room tools reach most places). Never use an
    owner save and never open `~/.config/unity3d/`. Never touch windows on this machine's desktop.
  - While ffx-multiplayer holds x-boss, one FFXU player runs there at a time; use x-left then.
- **Processes:** never `pgrep -f` or `pkill -f`. Stop only the PIDs you recorded.
- **Game data:** nothing derived from the game goes into git; pictures stay in `.scratch/`. The game folder,
  `upstream/` and ffx-rust are read-only. No GPL/LGPL code.
- **The machine:** one Unity job at a time; check `free -g` first and wait while under 10 GB. Code must be
  IL2CPP-safe. `tools/unity.sh` takes one machine-wide lock: never launch or close the Unity editor directly.
- **Commits:**
  - Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
    `unity/FFXUnity/Packages/`.
  - Then git add, `python3 -I tools/check-privacy.py`, and commit, with no attribution.
  - Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background and keep working.

## When done

Write `.scratch/saves-anywhere-2/REPORT.md`:
- line 1: `ready <sha>`;
- then each cause and fix (file:line), the before/after pictures' paths in `.scratch/`, the checks with numbers,
  the cost (main-thread work, render thread, GPU: mean + p95) where it applies, and the owner-check text (what to try
  in the next build).

Commit it last with `git add -f`. Clean your run folders on both boxes
(`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), then stop.
