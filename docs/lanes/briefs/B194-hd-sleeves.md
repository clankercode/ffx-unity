# B194 hd-sleeves: cloth for the high-detail party models' sleeves and skirts

Owner bug report (2026-12-10 02:22, build 105, Remastered, kino07, third-person camera), read-only copy:
`/data/projects/ffx-unity/.scratch/owner-2026-12-10/reports/2026-12-10_0222_kino07/`: "Yuna's LoD at this level doesn't have cloth physics? her sleaves are out".

Known: B116 hands-smooth follow-up (2) in `docs/lanes/BACKLOG.md`: spring cloth for the swapped `c10x` models' wide
sleeves and skirts (they stay in bind pose; `HighDetailClothDrape` covers strips and straps only). Code: B158
hd-faces (`HighDetailClothRetarget`, `ClothView.TickSwappedActor`), B185 hair (party hair motion, cluster filter,
landed 1cfbf5bb), B188 look-switch-mesh, B46 sword-tassels. Read their notes first.

## Do

1. With high-detail field models on, Yuna's sleeves and skirt, Lulu's skirt and belts, Wakka's and Tidus's loose
   parts, Rikku's scarf, Auron's coat and sleeves, Kimahri's loose parts (every `c10x` model) move like the game's
   PS2 cloth: hang with gravity, swing with the body, never through the body, smooth at ×1/×2/×4 and any fps.
   Fix it for all eight models, with a census of their cloth parts before and after.
2. Switching high-detail on/off and F7 looks keeps working (no stale cloth state, no wild vertices).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Cloth|HdFaces|ModelDetail|Hair|LookSwitch"`.
- Before/after close-up clips (walk and turn) of Yuna at kino07 and of at least three other party members, from
  developer saves.
- Cost (main/render/GPU mean + p95) with the full party on screen; `tools/xleft.sh sweep 7 15 27`.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **The owner's reports** are read-only copies: read `report.md`, `snapshot.txt`, `screenshot.png`, `map.png` and
  `player-log-tail.txt`; never write into them. Their saves stay where they are: players use developer saves only.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hd-sleeves`).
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

Write `.scratch/hd-sleeves/REPORT.md`:
- line 1: `ready <sha>`;
- then each cause and fix (file:line), the before/after pictures' paths in `.scratch/`, the checks with numbers,
  the cost (main-thread work, render thread, GPU: mean + p95) where it applies, and the owner-check text (what to try
  in the next build).

Commit it last with `git add -f`. Clean your run folders on both boxes
(`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), then stop.
