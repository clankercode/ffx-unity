# B249 farplane-look: the Farplane reports of 2026-12-10 (build 126)

Four owner bug reports from the Farplane (ikai01 gates, ikai06 inside), build 126, Remastered, ×1.5. Read-only copies
(report.md, screenshot.png, snapshot.txt, player-log-tail.txt, last-save, quick-save where there is one) are in the main
tree's `.scratch/owner-2026-12-13/reports/<name>/`. Read each `report.md` and `snapshot.txt` in full first. Save 210
(`--devsave=210`, B220 farplane-stop) reaches the Farplane.

1. **A pyrefly "freaking out" inside Chappu** (`2026-12-10_2328_ikai06`): "chappu has a pyrefly freaking out inside
   him, the ones outside move normally." A remastered pyrefly (PyreSmoke / the field pyreflies) is spawned or pinned
   inside a spirit's body and jitters. Find what anchors it (a bone or actor origin inside the mesh; a collision
   push-out loop) and fix for every pyrefly near an actor.
2. **The ghosts' transparency shows their inside geometry** (same report): "transparency is a little off for the
   'ghosts' here, like you can see some of the 3d geometry." The game draws the Farplane spirits semi-transparent; in
   FFXU you see their inner/back faces through them. Fix the class: a depth pre-pass (or the game's own draw order /
   z-write) for every see-through character, so only the front surface blends. Classic pixel for pixel.
3. **Pyreflies too bright at a distance; tails and colours lost** (`2026-12-10_2330_ikai06`, Third camera): "quite
   bright at a distance compared to how the classic version looks ... the tails and colors should be more visible at a
   distance too." Keep the far pyreflies' brightness near Classic's and keep their tails and hue visible with distance
   (size/alpha falloff by screen size, not a white blob). Measure: mean colour and tail length in pixels of far
   pyreflies, Classic vs Remastered, before and after (a still from the owner's camera).
4. **Lord Jyscal missing at the Farplane gates, and no Farplane boundary** (`2026-12-10_2338_ikai01`, cutscene):
   "Lord Jyskall doesn't appear here when he should. Also there should be like a farplane boundary thing drawn."
   Check the event in Classic and Remastered: is his model loaded and hidden (a culling, see-through or a fade rule
   from FFXU: B35 camera-cull, B104/B115 see-through, ActorFader), or never spawned (an unported call, as B220 found
   here)? The "boundary" is the game's own barrier effect at the gates: find whether FFXU skips or mis-draws it.
   Fix the cause for every actor and effect of its kind.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "<the filters you touched>"`.
- Live on x-boss (hidden) or x-left with devsave 210 or the owner's quick saves: stills of each item, before/after,
  Classic and Remastered.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/farplane-look tools/xleft.sh sweep 7 15 27` stays exact.
- Cost: pyrefly and see-through changes within about 0.1 ms GPU and main thread; 0 B GC a frame.
## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "IL2CPP-safe code", "test only what you touched", the frame-time rule,
  "Lua first, grow the API" for UI) and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/farplane-look`. Developer saves where they show the place (`--devsave=N`,
  `docs/dev-tools.md`). Where none does, the owner's read-only quick saves
  in the report folders may be copied only into your run folder on the box; delete them from both boxes when done.
  Never use `~/.config/unity3d/`. `--exclusive` runs last at most 300 s and are windowed only. Never touch windows
  on this machine's desktop.
- **Images:** don't open or read images. Judge from logs and numbers;
  list picture paths for the lead, who will look.
- **Processes:** never use `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded.
- **Game data:** nothing derived from the game goes into git; pictures and logs stay in `.scratch/farplane-look/`.
  The game folder, `upstream/` and ffx-rust are read-only. No GPL/LGPL code.
- **The machine:** one Unity job at a time. Check `free -g` first, and wait while it shows under 10 GB.
- **Commits:** restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, `python3 -I tools/check-privacy.py`, commit, with no attribution.
  Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background, wait on their exact PID, and keep working.

## When done

1. Write `.scratch/farplane-look/REPORT.md` (at most about 500 words, plus tables):
   line 1 `ready <sha>` (or `blocked <sha>`);
   per item: the cause, each change (file:line), the proof (numbers, log lines, picture paths); the tests and how each
   fails when its rule is broken; the checks with numbers; an owner-check text per item (what, where, which save).
   Items you could not fix: say why, and what would.
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes (`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), save
   copies included.
4. Stop, and reply with line 1 of REPORT.md.
