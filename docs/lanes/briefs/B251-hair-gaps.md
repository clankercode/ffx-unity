# B251 hair-gaps: gaps in Kimahri's beard and ponytail, Rikku's braid tassels

Owner bug reports from build 143 (`5fce8028`, Remastered, 3440×1440, 2026-12-13). Read-only copies (report.md,
screenshot.png, snapshot.txt, player-log-tail.txt, last-save, quick-save where made) are in the main tree's
`.scratch/owner-2026-12-13b/reports/<name>/`.
Read each `report.md` and `snapshot.txt` in full and look at each `screenshot.png`
first.

1. **Kimahri's beard has a gap or hole** (`2026-12-13_0139_kami01`, Thunder Plains Agency, close camera): "probably
   hair related, i was hoping this would be fixed with the other hair issues".
2. **A gap in Kimahri's ponytail** (`2026-12-13_0140_kami01`, same place).
3. **Rikku's braids miss the tassels at their ends** (`2026-12-13_0140_kami01_2`, same place).

All three are on the Remastered hair path that B245 hair-rebuild (landed f105f6f9e, `Runtime/Look/Hair/`) rebuilt,
with B198 hair-roots and B225 hair-blend before it. Find for each whether the rebuild drops or moves geometry
(a strand cut at a seam, a part filtered out as "not hair", a tassel mesh hidden as a duplicate, a blend weight that
pulls a ring of vertices off), compare with Classic and with the HD model's own parts, and fix the shared cause for
every character (a census over c001-c008 and the high-detail models: parts in vs parts drawn, holes along seams).

**In flight:** lane B246 `hair-cold-prep` (worktree `/data/projects/ffx-unity-wt/hair-cold-prep`) is moving hair
preparation onto a worker (`ClassicLibrary.Hair.cs`, `HairSource.cs`, `HairMeshArrays.cs`). Keep your change in the
rule that decides the geometry, not in the preparation plumbing, and merge `ffxu-dev` when B246 lands. Say in your
report which files you share with it.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Hair|Pose|Cloth|HdFaces|ModelDetail"`.
- Live: Kimahri and Rikku close up (`--pose-closeup` or the owner's quick save in each folder), Remastered and
  Classic, before/after stills of the beard, the ponytail and the braid ends; normal and high detail.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hair-gaps tools/xleft.sh sweep 7 15 27` stays exact.
- Hair prep cost not worse than ffxu-dev; 0 B GC a frame once prepared.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "IL2CPP-safe code", "test only what you touched", the frame-time rule,
  "Lua first, grow the API" for UI) and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hair-gaps`. Developer saves where they show the place (`--devsave=N`,
  `docs/dev-tools.md`). Where none does, the owner's read-only quick saves
  in the report folders may be copied only into your run folder on the box; delete them from both boxes when done.
  Never use `~/.config/unity3d/`. `--exclusive` runs last at most 300 s and are windowed only. Never touch windows
  on this machine's desktop.
- **Images:** look at your own before/after stills (Read the PNG); judge the look yourself, and list the
  pictures you judged from for the lead.
- **Processes:** never use `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded.
- **Game data:** nothing derived from the game goes into git; pictures and logs stay in `.scratch/hair-gaps/`.
  The game folder, `upstream/` and ffx-rust are read-only. No GPL/LGPL code.
- **The machine:** one Unity job at a time. Check `free -g` first, and wait while it shows under 10 GB.
- **Commits:** restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, `python3 -I tools/check-privacy.py`, commit, with no attribution.
  Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background, wait on their exact PID, and keep working.

## When done

1. Write `.scratch/hair-gaps/REPORT.md` (at most about 500 words, plus tables):
   line 1 `ready <sha>` (or `blocked <sha>`);
   per item: the cause, each change (file:line), the proof (numbers, log lines, picture paths); the tests and how each
   fails when its rule is broken; the checks with numbers; an owner-check text per item (what, where, which save).
   Items you could not fix: say why, and what would.
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes (`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), save
   copies included.
4. Stop, and reply with line 1 of REPORT.md.
