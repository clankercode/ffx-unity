# B253 weapon-flames: a better Remastered fire on weapons

Owner bug reports from build 143 (`5fce8028`, Remastered, 3440×1440, 2026-12-13). Read-only copies (report.md,
screenshot.png, snapshot.txt, player-log-tail.txt, last-save, quick-save where made) are in the main tree's
`.scratch/owner-2026-12-13b/reports/<name>/`.
Read each `report.md` and `snapshot.txt` in full and look at each `screenshot.png`
first.

1. **The Remastered flames on Auron's sword and other weapons "kinda look garbage"** (`2026-12-13_0144_kami00_a`,
   a battle). In the picture the blade fire is a few separate flame cones along the blade and at the hilt, not a
   sheet of fire hugging it. B178 battle-fire (landed 2a69d7f8, `blade_fire`/`gear_fire`) made it, and its review
   left this follow-up: "on long blades the 4 plumes read as separate cones; denser sheet or Classic blades".

Make weapon fire that reads as fire running along the whole blade: continuous along its length, licking up from the
edge, moving with the swing, lit like the room's other Remastered fire (B131 fire-looks, B161 fire-fixes). Compare
with Classic's own blade effect and keep its colour and timing. Every weapon with fire (Auron's flame weapons, any
gear or enemy that uses the same path). If two looks are close, make both and give the lead stills of each.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Fire|IntroFire|TorchBob|Modding"`.
- Live: a battle with Auron's fire weapon (the owner's quick save, or a devsave + `--battle=`), idle and attacking,
  Classic and Remastered, before/after stills and a short 60 fps clip.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/weapon-flames tools/xleft.sh sweep 7 15 27` stays exact.
- GPU and main thread within about 0.1 ms of ffxu-dev for one burning weapon; 0 B GC a frame.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "IL2CPP-safe code", "test only what you touched", the frame-time rule,
  "Lua first, grow the API" for UI) and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/weapon-flames`. Developer saves where they show the place (`--devsave=N`,
  `docs/dev-tools.md`). Where none does, the owner's read-only quick saves
  in the report folders may be copied only into your run folder on the box; delete them from both boxes when done.
  Never use `~/.config/unity3d/`. `--exclusive` runs last at most 300 s and are windowed only. Never touch windows
  on this machine's desktop.
- **Images:** look at your own before/after stills (Read the PNG); judge the look yourself, and list the
  pictures you judged from for the lead.
- **Processes:** never use `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded.
- **Game data:** nothing derived from the game goes into git; pictures and logs stay in `.scratch/weapon-flames/`.
  The game folder, `upstream/` and ffx-rust are read-only. No GPL/LGPL code.
- **The machine:** one Unity job at a time. Check `free -g` first, and wait while it shows under 10 GB.
- **Commits:** restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, `python3 -I tools/check-privacy.py`, commit, with no attribution.
  Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background, wait on their exact PID, and keep working.

## When done

1. Write `.scratch/weapon-flames/REPORT.md` (at most about 500 words, plus tables):
   line 1 `ready <sha>` (or `blocked <sha>`);
   per item: the cause, each change (file:line), the proof (numbers, log lines, picture paths); the tests and how each
   fails when its rule is broken; the checks with numbers; an owner-check text per item (what, where, which save).
   Items you could not fix: say why, and what would.
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes (`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), save
   copies included.
4. Stop, and reply with line 1 of REPORT.md.
