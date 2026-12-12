# B252 menu-models: 3D models in the menus (party picker weapons, aeon previews)

Owner bug reports from build 143 (`5fce8028`, Remastered, 3440×1440, 2026-12-13). Read-only copies (report.md,
screenshot.png, snapshot.txt, player-log-tail.txt, last-save, quick-save where made) are in the main tree's
`.scratch/owner-2026-12-13b/reports/<name>/`.
Read each `report.md` and `snapshot.txt` in full and look at each `screenshot.png`
first.

1. **Rikku's arms not attached, Tidus's sword at the wrong angle** in the Sphere Grid's party picker
   (`2026-12-13_0142_kami04`, "Choose a member"): "because the weapon is her whole arm I think". In the picture
   Rikku's weapon parts float as long sticks above her and her forearms are missing; Tidus's sword points up from
   his back. Find how the picker poses the weapon (B150 party-picker, B108 weapon-group, B145 reserve-pose) and
   attach every character's weapon as the game does: a weapon that replaces a body part (Rikku's) and one held in
   the hand or worn (Tidus, Wakka, Lulu, Kimahri, Auron, Yuna). Check every menu that draws party models.
2. **Aeon previews in the battle summon menu are small in the frame and unposed** (`2026-12-13_0147_kami00_a`):
   "should use their idle animations instead of unposed." Frame each aeon to fill its preview like the party
   portraits, and play its idle (B176/B132 animation layer, B145's reserve idle for the pattern).
3. Also in that picture, a debug-looking label at the top centre reads "Camera3053ato3600" over the battle. Find
   what draws it; if it is FFXU's, it must not show in a normal run.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "<the filters you touched>"`.
- Live: the Sphere Grid picker with every party member (a devsave with all seven, e.g. devsave 109) and the summon
  menu with several aeons (`--battle=` on a save with aeons), 16:9 and 21:9, both looks: before/after stills.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/menu-models tools/xleft.sh sweep 7 15 27` stays exact.
- Menu open cost within about 0.5 ms of ffxu-dev; 0 B GC a frame while open.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "IL2CPP-safe code", "test only what you touched", the frame-time rule,
  "Lua first, grow the API" for UI) and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/menu-models`. Developer saves where they show the place (`--devsave=N`,
  `docs/dev-tools.md`). Where none does, the owner's read-only quick saves
  in the report folders may be copied only into your run folder on the box; delete them from both boxes when done.
  Never use `~/.config/unity3d/`. `--exclusive` runs last at most 300 s and are windowed only. Never touch windows
  on this machine's desktop.
- **Images:** look at your own before/after stills (Read the PNG); judge the look yourself, and list the
  pictures you judged from for the lead.
- **Processes:** never use `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded.
- **Game data:** nothing derived from the game goes into git; pictures and logs stay in `.scratch/menu-models/`.
  The game folder, `upstream/` and ffx-rust are read-only. No GPL/LGPL code.
- **The machine:** one Unity job at a time. Check `free -g` first, and wait while it shows under 10 GB.
- **Commits:** restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, `python3 -I tools/check-privacy.py`, commit, with no attribution.
  Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background, wait on their exact PID, and keep working.

## When done

1. Write `.scratch/menu-models/REPORT.md` (at most about 500 words, plus tables):
   line 1 `ready <sha>` (or `blocked <sha>`);
   per item: the cause, each change (file:line), the proof (numbers, log lines, picture paths); the tests and how each
   fails when its rule is broken; the checks with numbers; an owner-check text per item (what, where, which save).
   Items you could not fix: say why, and what would.
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes (`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), save
   copies included.
4. Stop, and reply with line 1 of REPORT.md.
