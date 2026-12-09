# B192 ko-ragdoll: KO ragdolls not working, bodies sink into the ground

Owner bug report (2026-12-10 02:07, build 105, Remastered, ×2, Sinspawn Gui at Mushroom Rock Ridge), read-only copy:
`/data/projects/ffx-unity/.scratch/owner-2026-12-10/reports/2026-12-10_0207_kino02/`: "ragdoll not working, model clipping into ground. both tidus and yuna so far in this
fight (the only KOs)".

Code: R5 ragdolls (landed a5ea7cd, `briefs/R5-ragdolls.md`), the animation layer (B132 lanes, B173's classic ragdoll
plans read stored meshes), B181 battle-visuals-2, high-detail models (B158/B176). Read their notes in
`docs/lanes/BACKLOG.md` and `.scratch/landed/` first.

## Do

1. Reproduce a party KO in a battle on uneven or raised ground (kino02's Sinspawn Gui, and at least two other battle
   maps), both looks, ×1 and ×2. Find why the ragdoll doesn't run and why the body sinks below the floor (wrong floor
   height for the battle map, collider missing, ragdoll refused for high-detail or retargeted models, speed).
2. Fix the shared cause for every battle map: a census of battle maps' floor heights against where KO'd bodies come
   to rest, before and after. The KO'd body lies on the visible ground, never through it, and gets up cleanly on
   revive (Phoenix Down / Life).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Ragdoll|Battle|Anim"`.
- Before/after pictures or clips of a KO on kino02 and two other battle maps, from developer saves (`--battle=...`).
- Cost (main/render/GPU mean + p95) during a KO; `tools/xleft.sh sweep 7 15 27`.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **The owner's reports** are read-only copies: read `report.md`, `snapshot.txt`, `screenshot.png`, `map.png` and
  `player-log-tail.txt`; never write into them. Their saves stay where they are: players use developer saves only.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ko-ragdoll`).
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

Write `.scratch/ko-ragdoll/REPORT.md`:
- line 1: `ready <sha>`;
- then each cause and fix (file:line), the before/after pictures' paths in `.scratch/`, the checks with numbers,
  the cost (main-thread work, render thread, GPU: mean + p95) where it applies, and the owner-check text (what to try
  in the next build).

Commit it last with `git add -f`. Clean your run folders on both boxes
(`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), then stop.
