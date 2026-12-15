# Review and fix B392 aeons-page-ux (agy Gemini 4 Neon, high)

You own the independent review of lane B392 in `/data/projects/ffx-unity-wt/aeons-page-ux` (branch
`lane/aeons-page-ux`). The implementer reported `ready 1cb3d220f`; its report is `.scratch/aeons-page-ux/REPORT.md`;
the brief is `docs/lanes/briefs/B392-aeons-page-ux.md`. The diff is `git diff ffxu-dev...HEAD` (16 files: new
`AeonModelCache.cs`, `EnemyModelPreview`, `AeonsPage`, `AeonPreviewPane`, `ExtraMenusDriver` `Goal.Leave`,
`ExtraMenusModel`, `ExtraStyledPage`, `GameInput` pre-poll nav, `FieldMenuView`, USS, tests, self-test).

The lane's changes: all 10 aeon models preloaded in the background at start-up and kept resident (letter only on a
failed load); one Back leaves the Aeons page from the roster/status (tapping the game's Cancel through its hidden
states); Yojimbo / Magus Sisters Abilities says they can't learn abilities; Left/Right switches tabs and L1/R1
switches aeon from every view; every action reachable by pad, keyboard or mouse alone.

## Do

1. Merge `ffxu-dev` into the lane if it is behind, and commit the merge.
2. **Game state in step.** `Goal.Leave` taps the game's Cancel through `0xd → 6 → exit`. Check against
   `TkMenuCtrlSummon` (upstream ffx-rust, read-only) that no tap lands in a state where Cancel means something else
   (a Yes/No dialog, the teach confirm, a sub-menu), at ×1 and ×4 game speed, and with a fast double press. A stray
   tap must never leave the game in the main menu with our page still drawn, or the other way round.
3. **Pre-poll input.** `GameInput` now withholds Left/Right and L1/R1 from the game on this page. Check it is scoped
   to the Aeons page only (never other menus, battle or field), clears on leaving, and doesn't eat a press on the
   frame the page closes.
4. **Preload.** Report: 10/10 in 2.84-3.68 s background, +51.8 MB. Check it never stalls a frame on boot or a room
   load (main-thread work, not the gap), yields during map loads, survives F7 look switches and a return to title,
   frees on quit, and that `--no-aeon-preload` (or a failed load) still works with the letter. Is 51.8 MB resident
   acceptable? Say so in the review; the owner asked for "loaded from when the game first starts up".
5. **Devices.** Walk the report's parity table yourself: pad-only, keyboard-only, mouse-only, every row. Teach an
   ability and raise a stat with each. Look at Yojimbo and Magus Sisters, both looks, 16:9 and 21:9.
6. **Pictures.** Look at the lane's shots and take your own; say what each shows.
7. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode
  "AeonsPage|FieldMenu|MenuModel|Aeon|ExtraMenus|GameInput|MirroredModelCull|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/aeons-page-ux-review`, developer saves only (devsave 109).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/aeons-page-ux-review tools/xleft.sh --host x-left sweep 7 15 27`.

## Finish

Write `.scratch/aeons-page-ux/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`), line 2
`reviewed head <sha>`, then findings, fixes with commits, checks and follow-ups. Commit it last (`git add -f` for
REVIEW.md only, then commit it), then stop. Clean your run folders on both boxes.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Read-only: `upstream/`, ffx-rust, ff33, the game folder. Never open `~/.config/unity3d/` or any owner save; never
  load or copy an owner report's saves. Never commit a save.
- Long jobs run in the background; wait on their exact PID in the same turn and keep working. Don't end your turn
  while jobs run.
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded. No subagents.
- Players only via `tools/xleft.sh`; `--exclusive` (windowed runs only) at most 300 s.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
