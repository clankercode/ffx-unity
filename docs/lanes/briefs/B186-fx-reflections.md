# B186 fx-reflections: Effect reflections that reflect the right place

Owner bug report (2026-12-09, build 104, Mi'ihen battle with Ifrit, Remastered, ×2), read-only copy:
`/data/projects/ffx-unity/.scratch/owner-2026-12-10/reports/2026-12-09_2356_mihn00_a/`: "the reflections off fire and
some magic stuff are reflecting the wrong part of the
screen. so it's not producing the right kind of effect. this goes for more than just fire, there are magic effects,
water effects, etc."

FFXU draws reflections and glows of game effects in Remastered: screen-space reflections from R11/B127/B142 water,
the fire look (B59, B131, B136 fire-screen), effect capture (B76 fx-capture-cost), the effects reflection pass
(`fx-reflections`, landed 0f7cc0e) and the battle look. Some pass samples the screen at the wrong place for effect
pixels (a flipped or unscaled UV, the wrong viewport or SafeArea offset, a stale or half-size capture, MSAA resolve,
render scale or upscaler size, or the effect's depth missing from the depth used for the ray).

## Do (fix the class, not one effect)

1. Find every pass that reflects or refracts effect pixels (fire, magic, water spray, glows) and which screen
   texture, UVs and depth each uses. Reproduce with a battle that casts fire and other magic (Ifrit's Meteor Strike
   and Hellfire, black magic, a water spell) and the field fires in Mi'ihen; name the cause.
2. Fix it so a reflection shows what is really at the mirrored point, for every effect kind, at every render scale,
   upscaler, aspect ratio and window size; effects with no depth fall back to something correct (no reflection, or a
   local glow), never a wrong part of the screen.
3. Classic stays the game's own look.
4. Pictures before/after in `.scratch/` (the battle and a field fire, both looks), 16:9 and 21:9.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Water|Fire|Reflect|Effect|Ssr"`.
- `tools/xleft.sh sweep 7 15 27`.
- Cost before/after in that battle.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **The owner's reports** are read-only copies: read `report.md`, `snapshot.txt`, `screenshot.png`, `map.png` and
  `player-log-tail.txt`; never write into them. Their saves stay where they are: players use developer saves only.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/fx-reflections`).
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

Write `.scratch/fx-reflections/REPORT.md`:
- line 1: `ready <sha>`;
- then each cause and fix (file:line), the before/after pictures' paths in `.scratch/`, the checks with numbers,
  the cost (main-thread work, render thread, GPU: mean + p95) where it applies, and the owner-check text (what to try
  in the next build).

Commit it last with `git add -f`. Clean your run folders on both boxes
(`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), then stop.
