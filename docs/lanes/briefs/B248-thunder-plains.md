# B248 thunder-plains: the Thunder Plains reports of 2026-12-10/11 (build 126)

Six owner bug reports from the Thunder Plains, build 126, Remastered. Read-only copies (report.md, screenshot.png,
snapshot.txt, player-log-tail.txt, last-save, quick-save where there is one) are in the main tree's
`.scratch/owner-2026-12-13/reports/<name>/`. Read each `report.md` and `snapshot.txt` in full first.

1. **Colour-bar texture flashes** (`2026-12-11_0004_kami00`, `2026-12-11_0006_kami00`, field, ×1): "some textures ...
   have bad color rendering, like something is going wrong reading the texture ... usually only appear for a frame
   ... walking between the entry door to thunder plains and the first save sphere"; "often occur after battle, often
   on the edge of the screen. they look like colored bars, like a test texture or spectrum". In the 0006 screenshot
   (lead's look) a lightning tower's top shows a small white/black noise patch. Likely an uninitialised or recycled
   texture/render target drawn for a frame (texture streaming, a pool reuse after battle, the High texture path
   B112, a lightning effect texture, or an RT read before it is written). Find which draw shows it (a census of
   textures bound per draw for a frame after a battle return; a check that every sampled texture/RT has been written
   since it was (re)created) and fix the class.
2. **Lightning minigame drops the speed to ×1** (`2026-12-11_0003_kami00_a`): "For the lightning strikes minigame,
   don't set the speed back to 1x. the user will do that if they want to." The ×1 rule (`AlwaysAtOne`, B170/B177)
   holds the dodging; the owner wants their speed kept. Make it a setting, default **off** for this minigame (keep
   the player's speed), and say which other timed scenes share the rule; change only the lightning dodge unless the
   rule names it apart (ask nothing: report the list).
3. **A dodged-strikes counter under the minimap** (`2026-12-10_2356_kami00`): "add a visual lightning strikes dodged
   counter below the minimap for thunderplains." Read the game's own counters (the ones the Agency message in item 6
   reports: total dodged and consecutive) from game memory, show them in a small panel under the minimap in the
   Thunder Plains rooms only, in FFXU's UI style (Lua first if it fits). It updates on each dodge, 0 B GC a frame.
4. **Auron's Guard targets only Auron** (`2026-12-10_2354_kami00_a`, battle): "Auron's move guard only has a target
   list of auron, even though it's meant for protecting other party members." Check the game's own target flags
   for Guard (Classic look, same battle, does the game's own list allow allies?). If FFXU's target list (B85
   battle-menu-ux, B49 target-axes) narrows it, fix that for every command with the same flags.
5. **A monster's HP label off the top of the screen** (`2026-12-10_2357_kami00_a`): the Gold Element's HP bar (the
   owner thinks it is from the encounter-counter plugin) is drawn above the screen. Find which overlay draws it and
   clamp every per-monster label inside the safe area (with a marker if the monster is off-screen), for the class.
6. **Multi-part messages run together** (`2026-12-11_0019_kami01`, Thunder Plains Agency): the dodge-record message
   shows "Tit's Record15 lightning bolts have struck towards Tit.He successfully dodged ... bolts.In commemoration"
   with no spaces between sentences, and the player must press C several times with no sign that more follows. Find
   how the game joins these parts (the game shows them as a series of message pages), add the missing space or page
   break the game uses, and show a "more" mark (the game's own if it has one) when another page follows. Fix for every
   message with the same control codes (census the text tables for the codes).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "<the filters you touched>"`.
- Live on x-boss (hidden) or x-left, one run per item, with the owner's quick saves (0004/0006 have `quick-save/`)
  or devsaves.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/thunder-plains tools/xleft.sh sweep 7 15 27` stays exact.
## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "IL2CPP-safe code", "test only what you touched", the frame-time rule,
  "Lua first, grow the API" for UI) and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/thunder-plains`. Developer saves where they show the place (`--devsave=N`,
  `docs/dev-tools.md`). Where none does, the owner's read-only quick saves
  in the report folders may be copied only into your run folder on the box; delete them from both boxes when done.
  Never use `~/.config/unity3d/`. `--exclusive` runs last at most 300 s and are windowed only. Never touch windows
  on this machine's desktop.
- **Images:** don't open or read images. Judge from logs and numbers;
  list picture paths for the lead, who will look.
- **Processes:** never use `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded.
- **Game data:** nothing derived from the game goes into git; pictures and logs stay in `.scratch/thunder-plains/`.
  The game folder, `upstream/` and ffx-rust are read-only. No GPL/LGPL code.
- **The machine:** one Unity job at a time. Check `free -g` first, and wait while it shows under 10 GB.
- **Commits:** restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, `python3 -I tools/check-privacy.py`, commit, with no attribution.
  Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background, wait on their exact PID, and keep working.

## When done

1. Write `.scratch/thunder-plains/REPORT.md` (at most about 500 words, plus tables):
   line 1 `ready <sha>` (or `blocked <sha>`);
   per item: the cause, each change (file:line), the proof (numbers, log lines, picture paths); the tests and how each
   fails when its rule is broken; the checks with numbers; an owner-check text per item (what, where, which save).
   Items you could not fix: say why, and what would.
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes (`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), save
   copies included.
4. Stop, and reply with line 1 of REPORT.md.
