# B197 field-pyreflies: Remastered pyreflies in cutscenes and field rooms

Owner bug report (2026-12-10 03:13, build 105, Remastered, ×2, Moonflow south bank `genk01`, a cutscene), read-only
copy: `/data/projects/ffx-unity/.scratch/owner-2026-12-10/reports/2026-12-10_0313_genk01/`:
"we should replace the pyreflies in cutscenes with our new ones in remastered". The screenshot shows the game's own
flat pyrefly cards beside the party.

This is the B79 follow-up in BACKLOG ("B79 intro-pyreflies follow-ups"; survey in `Runtime/Effects/README.md`):
B79 tracks the opening's cheap field pyrefly emitters 1:1 with Remastered pyreflies (PyreSmoke). The rest are not
done: 174 programs across 26 maps (the rest of `znkd06`, Zanarkand ruins and Dome, Farplane, Cavern of the Stolen
Fayth, Macalania, Mushroom Rock, Bevelle, Home, Inside Sin, and the Moonflow). Read B79's, B109's (pyrefly-count) and
B181's notes first.

## Do

1. **Census:** every field/cutscene pyrefly emitter (program, map, texture filter), and which B79 already covers.
   Never match by the bare `14592_` texture stem (it repeats on unrelated fire and smoke).
2. **Replace them in Remastered:** one Remastered pyrefly for each of the game's own, following the game's cards
   1:1 (position, life, colour), smooth at ×1/×2/×4; the game's card hidden only where FFXU draws its own. Classic
   unchanged. Mixed programs need per-draw texture-filtered skipping in `EffectDrawView`, not whole-effect skips.
3. Leave the other looks (Macalania's diamond motes, Farplane ribbons, aurora curtains, Guadosalam's orbs) as the
   game's, and list them as follow-ups.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Pyre|IntroPyreflies|Effect|PyreSmoke"`.
- Before/after pictures and a 60 fps clip of genk01's cutscene and at least 5 other maps from the census, both looks.
- Cost (main-thread work, render thread, GPU: mean + p95) in the densest map.
- `tools/xleft.sh sweep 7 15 27`.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **The owner's reports** are read-only copies: read `report.md`, `snapshot.txt`, `screenshot.png`, `map.png` and
  `player-log-tail.txt`; never write into them. Their saves stay where they are: players use developer saves only.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/field-pyreflies`).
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

Write `.scratch/field-pyreflies/REPORT.md`:
- line 1: `ready <sha>`;
- then each cause and fix (file:line), the before/after pictures' paths in `.scratch/`, the checks with numbers,
  the cost (main-thread work, render thread, GPU: mean + p95) where it applies, and the owner-check text (what to try
  in the next build).

Commit it last with `git add -f`. Clean your run folders on both boxes
(`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), then stop.
