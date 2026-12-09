# B196 aeon-tutorial: the aeon-skill tutorial after Belgemine is blank; make tutorials skippable

Owner bug report (2026-12-10 03:11, build 105, Remastered, ×1.5, Moonflow north bank `genk00`), read-only copy:
`/data/projects/ffx-unity/.scratch/owner-2026-12-10/reports/2026-12-10_0311_genk00/`:
"aeon skill tutorial after belgamine is blank (and we should make it skippable)".

The snapshot shows `MainMask` 0x400080: slot 0x16 (`TkMenuCtrlTuto`, the game's tutorial controller, see
`UI/CutsceneSkip.cs:59`) with slot 7. FFXU draws nothing for it: the screen is black but for one message window
("and cannot be selected."). The game's own tutorial screen (an aeon's menu with its commands and abilities being
explained) never shows. The sphere-grid tutorial (B32, Rikku on the Al Bhed ship) is the same controller with the
grid open; B32's notes are in BACKLOG ("The sphere grid screen, and skippable tutorials").

## Do

1. **Census of the tutorial controller:** every story tutorial that opens slot 0x16 (aeon commands/abilities after
   Belgemine, the sphere grid, any others: find them from the event scripts or ffx-rust's menu code, read-only).
   For each: what the game shows, which menu slot it drives beside 0x16, and what FFXU shows now.
2. **Draw it:** show what the game shows for each tutorial, in FFXU's style (both looks), reusing the FFXU screens
   that already exist (aeon/party menus, the sphere grid view) driven by the game's own state, not a copy. Fix the
   class: no tutorial step may leave a blank screen.
3. **Skippable:** a clear "Skip tutorial" control (keyboard, pad and mouse; shown like Skip FMV) that ends the
   tutorial the way the game does, leaving the same game state as playing it through (flags, menus closed, control
   back). Reuse `CutsceneSkip`'s tutorial path where it fits. Add a Settings row if a default-on auto-skip is cheap.
4. Developer saves: find or make one before the Belgemine aeon tutorial (Moonflow north bank, after her duel); the
   brief's lead has no owner save for you. Use `--warp`/room tools and the debug launcher if needed.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Tutorial|CutsceneSkip|SphereGrid|FieldMenu|Message"`.
- Live on x-boss: each tutorial found played through and skipped, pictures in `.scratch/aeon-tutorial/` (both looks),
  and the game state after a skip matching a played-through run.
- Native if you touch it: `tools/native.sh clippy`, the native tests, build and `install-unity`.
- `tools/xleft.sh sweep 7 15 27`.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **The owner's reports** are read-only copies: read `report.md`, `snapshot.txt`, `screenshot.png`, `map.png` and
  `player-log-tail.txt`; never write into them. Their saves stay where they are: players use developer saves only.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/aeon-tutorial`).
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

Write `.scratch/aeon-tutorial/REPORT.md`:
- line 1: `ready <sha>`;
- then each cause and fix (file:line), the before/after pictures' paths in `.scratch/`, the checks with numbers,
  the cost (main-thread work, render thread, GPU: mean + p95) where it applies, and the owner-check text (what to try
  in the next build).

Commit it last with `git add -f`. Clean your run folders on both boxes
(`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), then stop.
