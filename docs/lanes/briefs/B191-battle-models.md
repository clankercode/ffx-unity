# B191 battle-models: Ipiria idle vertices, Sinspawn Gui head portrait

Owner bug reports (2026-12-10, build 105, Remastered, ×2), read-only copies under
`/data/projects/ffx-unity/.scratch/owner-2026-12-10/reports/`:
- `2026-12-10_0121_mihn04_b` (Mi'ihen Oldroad battle): "this Ipiria has a few frames of animations where some
  vertexes glitch out. a recording for like 5s of it's idle animation should capture it."
- `2026-12-10_0205_kino02` (Sinspawn Gui, Mushroom Rock Ridge): "the head in this fight (sinspawn gui) has no proper
  avatar in CTB bar".

Related, landed: B160 battle-fixes (a Dinonix vertex spike for a frame, klyt00; Lulu's CTB portrait), B188
look-switch-mesh (wild vertices on F7), B37 ctb-portraits, B92 multipart-battle, B172/B176 animation layer. Read their
BACKLOG notes and REVIEW.md files in `.scratch/landed/` first; the Ipiria glitch may be the same class as the Dinonix
spike (a bone or weight read for one frame, a keyframe wrap, or an interpolation across a loop seam).

## Do

1. **Ipiria vertices (class fix):** record its idle at ×1 and ×2, both looks (60 fps clip, 5-10 s), find the frames
   where vertices jump and the cause. Fix it for every monster with the same cause, not just the Ipiria: write a
   census (e.g. sample every battle monster's idle loop and flag per-frame vertex jumps far above its neighbours) and
   report how many models were affected before and after.
2. **Multi-part portraits:** a multi-part monster's parts (Sinspawn Gui's head and body, and the other multi-part
   fights B92 lists) each get a proper CTB portrait of that part, not a blank or the wrong part. Census every
   multi-part battle the game has and show pictures of at least four.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Battle|Portrait|Ctb|Anim|Multipart"`; native tests if you
  add a read.
- Before/after clips of the Ipiria idle and pictures of Sinspawn Gui's CTB bar, from developer saves
  (`--battle=...`).
- `tools/xleft.sh sweep 7 15 27`.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **The owner's reports** are read-only copies: read `report.md`, `snapshot.txt`, `screenshot.png`, `map.png` and
  `player-log-tail.txt`; never write into them. Their saves stay where they are: players use developer saves only.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/battle-models`).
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

Write `.scratch/battle-models/REPORT.md`:
- line 1: `ready <sha>`;
- then each cause and fix (file:line), the before/after pictures' paths in `.scratch/`, the checks with numbers,
  the cost (main-thread work, render thread, GPU: mean + p95) where it applies, and the owner-check text (what to try
  in the next build).

Commit it last with `git add -f`. Clean your run folders on both boxes
(`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), then stop.
