# Review and fix B379 mod-toast-fit (glm-5.4, medium)

You own the independent review of lane B379 in `/data/projects/ffx-unity-wt/mod-toast-fit` (branch
`lane/mod-toast-fit`). The implementer reported `ready 709fcd223`; its report is `.scratch/mod-toast-fit/REPORT.md`
(runs and a width calculator beside it); the brief is `docs/lanes/briefs/B379-mod-toast-fit.md`. The diff is
`git diff ffxu-dev...HEAD` (`ModHost.cs`, `ModHost.Api6/12/16/17/18.cs`, `ModRuntime.cs`, grant-ap's `main.lua`,
`ModdingToastFitTests` and three changed pins in `ModdingTests`, `ModdingApi12Tests`, `ModdingApi16Tests`).

The lane: the mod host now shows every mod toast from one place (eight before) and cuts every text to the pickup
feed's row at a word's end with "…" (`ffxu.ui.toast`, a stopped mod, a refused clip, a refused cheat, a cheat's
answer), keeping B370's mod-name rule. A regular row uses a new width table (not B370's bold measure); a name under
110 px takes only its own width.

## Do

1. Merge `ffxu-dev` into the lane if it is behind, and commit the merge.
2. **Every path.** List every place a mod can put text on the toast feed (grep `Toast`, `ShowToast`, `Pickup`, the
   feed's API in `ModHost*` and `ModRuntime`, and any Lua-reachable call); each must go through the one place now.
   Say if any still bypasses it.
3. **The cut is right.** At a word's end, never mid-word unless one word is wider than the row; "…" counted in the
   width; empty, whitespace-only, very long, no-space (CJK), and rich-text or `<` `>` input (no tag injection, no
   broken tags; B357 had a rich-text fix); a name wider than the row. The width table matches the font the feed
   really uses (regular vs bold, and the UI scale): check against the measure the feed draws with.
4. **The three changed pins** in other lanes' tests: each change is the intended new text, not a loosened check;
   the full reason still reaches the log and the Esc › Mods note.
5. **Tests fail first** on ffxu-dev's runtime files (revert them in a scratch commit, run, restore). Add a test for
   the Esc › Mods note showing the whole text (the report says it is untested).
6. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Modding|Toast|Pickup|Cheat|Primer|ModsUi|Anim"`.
- No live runs needed unless you change product code; then `--selftest-mod-actions` and `--selftest-mods-ui` on x-left
  with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/mod-toast-fit-review` (developer saves only). You can't read images:
  log the drawn text and its width instead.

## Finish

Write `.scratch/mod-toast-fit/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`), line 2
`reviewed head <sha>`, then findings, fixes with commits, checks and follow-ups. Commit it last (`git add -f` for
REVIEW.md only, then commit it), then stop. Clean any run folders you made on both boxes.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Read-only: `upstream/`, ffx-rust, ff33, the game folder. Never open `~/.config/unity3d/` or any owner save.
- Long jobs run in the background; wait on their exact PID (`tail --pid=<pid> -f /dev/null`) inside your turn and keep
  working. Don't end your turn while a job runs.
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded. No subagents.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
