# Review and fix B384 blitz-top-scorers (agy Gemini 4 Neon, high)

You own the independent review of lane B384 in `/data/projects/ffx-unity-wt/blitz-top-scorers` (branch
`lane/blitz-top-scorers`). The implementer reported `ready b7f497525`; its report is
`.scratch/blitz-top-scorers/REPORT.md`; the brief is `docs/lanes/briefs/B384-blitz-top-scorers.md`. The diff is
`git diff ffxu-dev...HEAD` (34 files: native `blitz_scorers.rs` + `ffxu_blitz_scorers` ABI, C# `BlitzScorers`,
`BlitzCards` mod-section hook, `HudAvoidance.CollectBlitzMatchKeepOuts`, `ModWindows`, Mod API 21, `docs/modding.md`,
the bundled Lua mod `StreamingAssets/mods/blitz-scorers/`, tests, self-test).

The lane's changes: Spira League / Yevon Cup top scorers (top 5, ours highlighted) read from the save data plus the
live goal log; shown on the half-time set-up card and in a small in-match window during League/Tournament matches
only; a bundled Lua mod, on by default, toggleable in Settings › Mods; both looks.

## Do

1. Merge `ffxu-dev` into the lane if it is behind, and commit the merge.
2. **Game truth.** Check every offset in the report's table against `upstream/ffx-rust` (read-only) and the blitz
   scripts: the league/cup goal tables, `goal_log` (sentinel 92, `+100` encoding, overtime), `competition_mode`,
   `match_half`, `league_round`, `tourney_state`, story-progress gate. The live fold must never double-count at
   full-time, never count a goal from a previous match (stale log), and ties must rank like the game's own table if
   the game shows one. Read-only: the reader must never write game memory.
3. **When it shows.** Hidden in Exhibition, the Luca story match, the tutorial, the stadium menu, outside blitzball,
   during cutscenes and the Esc menu; shown in League and Tournament matches and at half-time. Turning the mod off in
   Settings › Mods removes both the window and the card section live.
4. **Layout.** The in-match window sits clear of the TIME/score strip, radar, stat rows, play menu, minimap, tech card
   and the game's own text at 4:3, 16:9, 21:9 and UI scale 1-2 (in the lane's `match-16x9-remastered.png` it sits
   left of the TIME strip at the bottom; judge whether that's the right corner, the brief asked bottom-right). The
   card section stays below the player stats and never pushes the card off screen.
5. **Mod API 21.** The new API surface follows the Lua API rules in RULES / `docs/modding.md` (read-only tables,
   budgets, versioning); an older mod still loads; hot reload works.
6. **Cost.** Per-frame allocations and main-thread time in a match with the window open, and with the mod off: none
   per frame in steady state; native reads only on change or at a bounded rate.
7. **Pictures.** Look at the lane's shots and take your own (match + half-time, both looks, 16:9 and 21:9); say what
   each shows.
8. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/native.sh test` and `tools/native.sh clippy`; `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Blitz|Modding|ModWindows|HudAvoid|LuaApi"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-top-scorers-review`, developer saves only; the report's
  `--selftest-blitz-scorers=make-save` recipe from devsave 82 makes a Round 2 pack (delete it when done, never commit).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-top-scorers-review tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Finish

Write `.scratch/blitz-top-scorers/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`),
line 2 `reviewed head <sha>`, then findings, fixes with commits, checks and follow-ups. Commit it last (`git add -f`
for REVIEW.md only, then commit it), then stop. Clean your run folders on both boxes.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Read-only: `upstream/`, ffx-rust, ff33, the game folder. Never open `~/.config/unity3d/` or any owner save; never
  load or copy an owner report's saves. Never commit a save.
- Long jobs run in the background; wait on their exact PID and keep working. Don't end your turn while jobs run.
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded. No subagents.
- Players only via `tools/xleft.sh`; `--exclusive` (windowed runs only) at most 300 s.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
