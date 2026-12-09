# B189 aeon-preview: Aeon status preview when summoning

Owner bug report (2026-12-10, build 105, Mi'ihen battle, Remastered), read-only copy:
`/data/projects/ffx-unity/.scratch/owner-2026-12-10/reports/2026-12-10_0058_mihn02/`: "when summoning an aeon, we need
to show a status preview for them (HP, MP, overdrive,
etc)".

Code: the battle menus and HUD (B21, B84 battle-hud, B85 battle-menu-ux, B160), gear compare (B80, a preview pane
beside a list), portraits (B37, B87), the status page (B162) for the stat layout. FFXU never writes game state.

## Do

1. In the Summon list, the highlighted aeon shows a preview card beside the list: name, portrait, HP and MP (current
   and max), overdrive gauge and its mode, Strength/Magic/Defence/Magic Defence/Agility, and its special abilities
   if the game lists them. All values read from the game (natively if needed, read-only, bounds-checked).
2. Mouse hover and keyboard/pad cursor both drive it; it never covers the list or the turn order; it fits 16:9 and
   21:9 and small windows; both looks (Classic keeps the game's own window style where FFXU draws Classic menus).
3. Values match the game's own aeon status screen for at least three aeons (pictures).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Battle|Summon|Aeon|Hud"`; native tests if you add a read.
- A live x-boss battle with a devsave that has aeons: pictures of the list with the card.
- `tools/xleft.sh sweep 7 15 27`.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **The owner's reports** are read-only copies: read `report.md`, `snapshot.txt`, `screenshot.png`, `map.png` and
  `player-log-tail.txt`; never write into them. Their saves stay where they are: players use developer saves only.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/aeon-preview`).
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

Write `.scratch/aeon-preview/REPORT.md`:
- line 1: `ready <sha>`;
- then each cause and fix (file:line), the before/after pictures' paths in `.scratch/`, the checks with numbers,
  the cost (main-thread work, render thread, GPU: mean + p95) where it applies, and the owner-check text (what to try
  in the next build).

Commit it last with `git add -f`. Clean your run folders on both boxes
(`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), then stop.
