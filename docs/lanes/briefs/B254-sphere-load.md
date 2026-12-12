# B254 sphere-load: a save made at a save sphere loads at the area's start

Owner bug reports from build 143 (`5fce8028`, Remastered, 3440×1440, 2026-12-13). Read-only copies (report.md,
screenshot.png, snapshot.txt, player-log-tail.txt, last-save, quick-save where made) are in the main tree's
`.scratch/owner-2026-12-13b/reports/<name>/`.
Read each `report.md` and `snapshot.txt` in full and look at each `screenshot.png`
first.

1. **Loading a save made at a save sphere put the party back at the start of the area, not at the sphere**
   (`2026-12-13_0201_kami03`, Thunder Plains North): "loading from a save i made at a sphere just now (save 242) put
   me back at the start of the level". The report's `last-save/ffx_246` is the classic-book save written a minute
   before ("Save 246"); the owner names 242. Check both if present.

First find what the original game does: a save written at a save sphere stores the room and an entrance; check
whether the game places the party at the sphere (its own load path in the event script / the save's position
fields) and whether FFXU's load (B14 save-anywhere, B148 load-anywhere, B103 quick names, the classic book) keeps
or drops it. If the game's own rule puts the party at the entrance, say so as a finding with the evidence. Otherwise
fix the class: every sphere save in every area loads where the game would put it.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "<the filters you touched>"`; native tests and clippy for
  touched crates.
- Live: save at a sphere (a devsave by one, or the owner's `last-save/ffx_246` copied into your run folder), load it
  from the title and from the Esc menu, and log the leader's position against the sphere's; at least three areas.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sphere-load tools/xleft.sh sweep 7 15 27` stays exact.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "IL2CPP-safe code", "test only what you touched", the frame-time rule,
  "Lua first, grow the API" for UI) and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sphere-load`. Developer saves where they show the place (`--devsave=N`,
  `docs/dev-tools.md`). Where none does, the owner's read-only quick saves
  in the report folders may be copied only into your run folder on the box; delete them from both boxes when done.
  Never use `~/.config/unity3d/`. `--exclusive` runs last at most 300 s and are windowed only. Never touch windows
  on this machine's desktop.
- **Images:** look at your own before/after stills (Read the PNG); judge the look yourself, and list the
  pictures you judged from for the lead.
- **Processes:** never use `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded.
- **Game data:** nothing derived from the game goes into git; pictures and logs stay in `.scratch/sphere-load/`.
  The game folder, `upstream/` and ffx-rust are read-only. No GPL/LGPL code.
- **The machine:** one Unity job at a time. Check `free -g` first, and wait while it shows under 10 GB.
- **Commits:** restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, `python3 -I tools/check-privacy.py`, commit, with no attribution.
  Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background, wait on their exact PID, and keep working.

## When done

1. Write `.scratch/sphere-load/REPORT.md` (at most about 500 words, plus tables):
   line 1 `ready <sha>` (or `blocked <sha>`);
   per item: the cause, each change (file:line), the proof (numbers, log lines, picture paths); the tests and how each
   fails when its rule is broken; the checks with numbers; an owner-check text per item (what, where, which save).
   Items you could not fix: say why, and what would.
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes (`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), save
   copies included.
4. Stop, and reply with line 1 of REPORT.md.
