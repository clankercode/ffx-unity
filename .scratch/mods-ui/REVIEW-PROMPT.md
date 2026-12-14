# Review and fix B357 mods-ui (agy Gemini 4 Neon, high)

You own the independent review of lane B357 in `/data/projects/ffx-unity-wt/mods-ui` (branch `lane/mods-ui`). The
implementer reported `ready 9dcdab46e`; its report is `.scratch/mods-ui/REPORT.md`; the brief is
`docs/lanes/briefs/B357-mods-ui.md` (owner: redesign Settings › Mods as cards with checkboxes and animations, and use
button groups instead of steppers across Settings). The diff is `git diff ffxu-dev...HEAD` (23 files, about 3800
lines: `PcMenuModCard`, `ModsPage`, `PcMenuChoiceRow`, `OptionsPanel` with 56 rows moved to `ChoiceRow`, `ModHost`
keeps settings of an off mod, mod.toml `description`, Bool `labels`, `ModsUiSelfTest`, `SettingsChoiceGroupsTests`,
`RULES.md` rule). The lane ran its own review pass (`69be3f4bf`); yours is the independent one.

## Do

1. First merge `ffxu-dev` into the lane if it is behind, and commit the merge.
2. The 56 migrated rows: for every one, the button group must read and write exactly the same setting value as
   the old stepper (same order, same default, same live apply, same restart note, same command-line lock and
   greyed state, same "visible/enabled when" rules). A mismatch on any row is a blocker. Check rows whose old
   stepper had side effects on change (Look, Shadows, Window mode, VSync, Game speed, Lua mods, Allow cheat mods).
3. Mods page: turning a mod off keeps its settings (and they come back when it is turned on again, after a
   restart too); the error card for a broken mod; reload all; a mod's `description` and Bool `labels` from Lua are
   length-capped and can't inject markup; budgets (B62/B91) unchanged.
4. Input: keyboard, pad and mouse reach every row and card; focus never lands in a closed drawer or a hidden row;
   the wheel steps button groups only where intended; Back/Esc and mouse-back close drawers then pages as before.
5. Layout: every Settings page at 1024×768, 1280×720, 1920×1080, 2560×1080, Interface scale 100% and the largest,
   both looks, plus one long-text language (DE or FR); no clipping, no overlap (look at `.scratch/mods-ui/shots/`).
6. Cost: opening Settings and switching pages (main-thread ms, allocations); idle Settings allocates 0 B per frame;
   animations run on unscaled time and stop when settled.
7. `OptionsPanel.ApplyPipeline` now skips outside Play mode: confirm it can't skip in a player build or at start.
8. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Options|PcMenu|Mods|Modding|BossBars|ButtonRow|Settings|UssStyleSheet|QuitCodes"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/mods-ui-review`, developer saves only: `--selftest-mods-ui`, plus
  changing five migrated rows by hand-driven self-test and confirming the game reacts (look, shadows, speed, VSync,
  a mod on/off).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/mods-ui-review tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Finish

Write `.scratch/mods-ui/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`), line 2
`reviewed head <sha>`, then findings, fixes with commits, checks, follow-ups and the owner-check line. Commit it last
(`git add -f` for REVIEW.md only, then commit it), then stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Long jobs run in the background; wait on their exact PID and keep working.
- Players only through `tools/xleft.sh`; developer saves only; never `~/.config/unity3d/`; nothing derived from the
  game in git; clean the boxes after (`--host x-left clean --all`, `--host x-boss clean --all`).
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded. No subagents.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
