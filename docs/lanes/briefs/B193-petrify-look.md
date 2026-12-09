# B193 petrify-look: petrified fighters look like stone

Owner bug report (2026-12-10 02:30, build 105, Remastered, Djose Highroad battle), read-only copy:
`/data/projects/ffx-unity/.scratch/owner-2026-12-10/reports/2026-12-10_0230_kino04_a/`:
"when petrified (stone), characters should have a physical effect showing them as
stoney. right now they just freeze."

Code: battle VFX (B181 battle-visuals-2), character materials (`ClassicMaterials`, ClassicCharacter shader), the
status readers the battle HUD uses (B84, B160), ragdolls (R5) and pyreflies for shatter. First check what the game
itself draws for Petrify (the PS2/HD game greys the model): if the port is missing the game's own effect, restore it
in both looks; then add the Remastered look.

## Do

1. Read each fighter's Petrify status from the game (read-only, natively if needed). In both looks, a petrified
   party member or monster shows the game's own stone look. In Remastered, add a stone surface: grey, rough,
   lightly cracked, with a short transition in and out (no pop), smooth at ×1/×2/×4.
2. When a petrified fighter is shattered (the game removes it), keep the game's own effect, and in Remastered add a
   crumble into pieces if it fits cost.
3. The effect clears at once on Soft/Esuna/revive and never sticks after the battle.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Battle|Status|Petrif|Material"`; native tests if you add a
  read.
- Pictures/clips of a petrified party member and monster in both looks, from developer saves (`--battle=...`; the
  Basilisk in Djose Highroad battles petrifies).
- Cost (main/render/GPU mean + p95); `tools/xleft.sh sweep 7 15 27`.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **The owner's reports** are read-only copies: read `report.md`, `snapshot.txt`, `screenshot.png`, `map.png` and
  `player-log-tail.txt`; never write into them. Their saves stay where they are: players use developer saves only.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/petrify-look`).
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

Write `.scratch/petrify-look/REPORT.md`:
- line 1: `ready <sha>`;
- then each cause and fix (file:line), the before/after pictures' paths in `.scratch/`, the checks with numbers,
  the cost (main-thread work, render thread, GPU: mean + p95) where it applies, and the owner-check text (what to try
  in the next build).

Commit it last with `git add -f`. Clean your run folders on both boxes
(`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), then stop.
