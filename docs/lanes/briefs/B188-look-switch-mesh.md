# B188 look-switch-mesh: No wild vertices when switching looks

Owner bug report (2026-12-09, build 104, Mi'ihen Highroad central, Classic, ×2), read-only copy:
`/data/projects/ffx-unity/.scratch/owner-2026-12-10/reports/2026-12-09_2348_mihn08/`: "sometimes, there are interesting
mesh errors swapping between remastered and classic.
vertexes can go a bit wild."

Code: the live look switch (F7: B67 live-look, B75 look-switch, B86), the field models and their skinning (B77
pose-cost, the animation layer B132 lanes, B116 hands-smooth, high-detail models B158), the room meshes
(R13 rooms-3d), foliage and flora (R6, R9, B141), and the Classic look (`ClassicLibrary`, `ClassicMaterials`).

## Do (fix the class)

1. Reproduce: switch looks repeatedly (F7) in mihn08 and two other rooms with NPCs, monsters walking and flora, at
   ×1 and ×2, while walking and standing; also during a room change and right after a battle. Capture the frames
   where vertices spike (`--selftest` look-switch tools exist; record per-frame pictures in `.scratch/`).
2. Find the cause: a skinning or blend buffer used before it is filled, a bone palette from the other look, a
   mesh swapped while a job still writes it, smoothing state left over, interpolation between poses of two meshes.
3. Fix it for every model kind that shares the cause; a test that would have caught it.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Look|Classic|Model|Skin|Anim"`.
- `tools/xleft.sh sweep 7 15 27`.
- 100 look switches in mihn08 with 0 bad frames (state how you detect one).

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **The owner's reports** are read-only copies: read `report.md`, `snapshot.txt`, `screenshot.png`, `map.png` and
  `player-log-tail.txt`; never write into them. Their saves stay where they are: players use developer saves only.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/look-switch-mesh`).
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

Write `.scratch/look-switch-mesh/REPORT.md`:
- line 1: `ready <sha>`;
- then each cause and fix (file:line), the before/after pictures' paths in `.scratch/`, the checks with numbers,
  the cost (main-thread work, render thread, GPU: mean + p95) where it applies, and the owner-check text (what to try
  in the next build).

Commit it last with `git add -f`. Clean your run folders on both boxes
(`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), then stop.
