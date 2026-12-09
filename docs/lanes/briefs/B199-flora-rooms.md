# B199 flora-rooms: grass only where the room is grassy (Moonflow north bank road)

Owner bug report (2026-12-10 03:50, build 109, Remastered, Moonflow North Bank Road `genk16`), read-only copy:
`/data/projects/ffx-unity/.scratch/owner-2026-12-10/reports/2026-12-10_0350_genk16/`:
"this room probably shouldn't have grass tho it does look neat." The screenshot shows thick bright grass filling
the floor in front of a dark rock wall.

Code: R6 foliage, B100 kilika-flora, B126 indoor-tufts, B141 foliage-distance, B179 field-flora (`FloraBiome`,
`Runtime/Look/Flora/`, `FoliageRuntime.cs`). Read their BACKLOG entries first; B179 left "indoor rooms with Ground
materials count as Field" (`FloraBiome.cs:67`) as an owner's call in check 175.

## Do

1. **Why genk16 gets grass:** which surfaces, which rule (biome, material, walk mesh), and what the game's own
   texture shows there (dirt, rock, path, grass).
2. **Census over every outdoor room with flora** (at least the 156 from B179): does the grass sit on ground the
   game paints as grass or plants? Flag rooms where it sits on dirt, rock, sand, path or paving. Pictures of the
   worst 10 before.
3. **Fix the class:** grass and tufts only where the ground's own texture reads as vegetation (or keep them sparse
   at its edges); bare ground stays bare. Keep the rooms the owner liked (Mi'ihen, Kilika woods, Besaid) as they are:
   before/after pictures of those too.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Foliage|Flora|KilikaFlora|IndoorTufts"`.
- Census numbers before/after and pictures (genk16 + the worst 10 + 3 liked rooms), both looks (Classic unchanged).
- Cost in a dense room (main-thread work, render thread, GPU: mean + p95).
- `tools/xleft.sh sweep 7 15 27`.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **The owner's reports** are read-only copies: read `report.md`, `snapshot.txt`, `screenshot.png`, `map.png` and
  `player-log-tail.txt`; never write into them. Their saves stay where they are: players use developer saves only.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/flora-rooms`).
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

Write `.scratch/flora-rooms/REPORT.md`:
- line 1: `ready <sha>`;
- then each cause and fix (file:line), the before/after pictures' paths in `.scratch/`, the checks with numbers,
  the cost (main-thread work, render thread, GPU: mean + p95) where it applies, and the owner-check text (what to try
  in the next build).

Commit it last with `git add -f`. Clean your run folders on both boxes
(`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), then stop.
