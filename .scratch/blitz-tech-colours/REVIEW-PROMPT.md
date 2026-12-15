# Review and fix B376 blitz-tech-colours (agy Gemini 4 Neon, high)

You own the independent review of lane B376 in `/data/projects/ffx-unity-wt/blitz-tech-colours` (branch
`lane/blitz-tech-colours`). The implementer reported `ready 42513a3a7`; its report is
`.scratch/blitz-tech-colours/REPORT.md` (logs beside it); the brief is `docs/lanes/briefs/B376-blitz-tech-colours.md`.
The diff is `git diff ffxu-dev...HEAD` (10 files: `MessageView` markup and palette, blitz menus, tests).

## What changed, and why it needs care

1. `MessageView.Markup` now keeps both nibbles of a colour code (face and echo), as the game's `TOSetDrawInfo` does,
   so `{0a:b1}` (learnable blitz techniques) draws cyan `#9cf6fb`.
2. **Global:** `MessageView`'s palette is now the game's tint table (FFX.exe `0x00b5f890`: grey `#8c8c8c`, yellow
   `#ffd800`, red `#ff4324`, pink `#ff8be0`, cyan `#39ecf7`). Every coloured line of game text that FFXU draws changes:
   headings, dimmed names, selected commands, tutorial and Al Bhed colours, in both looks.

## Do

1. Merge `ffxu-dev` into the lane if it is behind, and commit the merge.
2. **The table.** Check the five colours against the game's own table (read-only: ffx-rust, upstream, the game's
   executable as data). Say which source you read. Check the face/echo rule against `TOSetDrawInfo`.
3. **Every user of `MessageView`'s colours.** List the screens that draw coloured game text through it (dialogue,
   tutorial windows, Al Bhed known letters (B47 palette 6, pink), menus, blitz, shops, results, the Triangle menu,
   sphere grid, help lines) and the codes each uses. For each, say whether the new colour is what the game draws.
   Nothing that was right before may now be wrong: B47's `{0a:a1}` stays white; Al Bhed pink stays pink.
4. **Pictures, your own, developer saves only.** Before (ffxu-dev) and after, both looks, and look at them: the blitz
   Set Mark card with a learnable technique (developer save 24, as the report did) and at least three other screens
   with coloured text (for example a tutorial window, a shop or menu heading, an Al Bhed line). A whole blitz match
   doesn't fit 300 s; use whatever gets you to the card fastest.
5. **Tests.** The new tests must fail on ffxu-dev's `MessageView` (revert it in a scratch commit, run, restore).
6. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Blitz|MessageText|MessageView|KeyHint|GameUi|Tutorial|AlBhed"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-tech-colours-review`, developer saves only.
- If you change product code: `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-tech-colours-review tools/xleft.sh --host
  x-left sweep 7 15 27` exact.

## Finish

Write `.scratch/blitz-tech-colours/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`),
line 2 `reviewed head <sha>`, then findings (with the screen list from step 3), fixes with commits, checks and
follow-ups. Commit it last (`git add -f` for REVIEW.md only, then commit it), then stop. Clean your run folders on
both boxes.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Read-only: `upstream/`, ffx-rust, ff33, the game folder. Never open `~/.config/unity3d/` or any owner save.
- Long jobs run in the background; wait on their exact PID and keep working. Don't end your turn while jobs run.
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded. No subagents.
- Players only via `tools/xleft.sh`; `--exclusive` (windowed runs only) at most 300 s.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
