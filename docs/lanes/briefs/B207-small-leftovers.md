# B207 small-leftovers: stage clip globals and paused pyrefly rebuilds

Two small follow-ups from today's reviews.

1. **Stage draws still run the room's see-through and scenery clip** (B204 review follow-up 1,
   `/data/projects/ffx-unity/.scratch/landed/mirror-params/REVIEW.md`). Classic stage draws (spoils, party picker,
   loading showcase, portraits, enemy preview) run `SeeThroughClip`/`RoomSceneryClip`, which read
   `_FfxuSceneryBounds` and `_ffxu_see_from` through screen UV, now at the atlas size. The stages zero
   `_ffxu_see_from` in `BeginStudioGlobals` (e.g. `UI/PartyPicker/PartyPickerStage.cs:1432`). Make every stage
   immune the same way (zero `_FfxuSceneryBounds` too, and restore it), for every stage, not one. Show it: a 21:9
   2D room with the results screen open, before/after.
2. **Burst-only pyrefly meshes rebuild on paused frames** (B202 follow-up 1, `PyreSmoke.TickInner`,
   `Runtime/Effects/Remaster/PyreSmoke.cs:817`, about 0.18 ms). B79's rule is "skip the rebuild when paused";
   make it hold for the burst-only path too, without freezing a frame that still needs one (look switch F7, resize,
   ×1/×2/×4 change while paused).

## Checks

- `tools/unity.sh check`; then
  `tools/unity.sh test EditMode "Pyre|PyreSmoke|Spoils|PartyPicker|Portrait|LoadingView|EnemyModel|SeeThrough"`.
- Paused zkrn03 (or the opening) cost before/after: main-thread work, render thread, GPU (mean + p95), 0 B GC.
- `tools/xleft.sh sweep 7 15 27`.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **The owner's reports** are read-only copies: read `report.md`, `snapshot.txt`, `screenshot.png`, `map.png` and
  `player-log-tail.txt`; never write into them. Their saves stay where they are: players use developer saves only.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/small-leftovers`).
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

Write `.scratch/small-leftovers/REPORT.md`:
- line 1: `ready <sha>`;
- then each cause and fix (file:line), the before/after evidence paths in `.scratch/`, the checks with numbers,
  the cost (main-thread work, render thread, GPU: mean + p95) where it applies, and the owner-check text (what to try
  in the next build).

Commit it last with `git add -f`. Clean your run folders on both boxes
(`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), then stop.
