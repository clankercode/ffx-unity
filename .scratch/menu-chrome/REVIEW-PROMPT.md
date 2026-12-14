# Review and fix B350 menu-chrome (agy Gemini 4 Neon, high)

You own the independent review of lane B350 in `/data/projects/ffx-unity-wt/menu-chrome` (branch
`lane/menu-chrome`). The implementer reported `ready 56a1fec8d`; its report is `.scratch/menu-chrome/REPORT.md`;
the brief is `docs/lanes/briefs/B350-menu-chrome.md` (owner reports 2121/2133/2205: a mouse Back button in the
Triangle menu, one scroll bar style everywhere, hover shows a row's description). The diff is
`git diff ffxu-dev...56a1fec8d`.

## Do

1. Back button: every Triangle page has exactly one Back (none doubled, none missing; list the pages you checked),
   it steps one level up like Esc/Circle, it never fires the game's cancel twice, and it is hidden or harmless
   during name entry, battle, saves, the shop and cutscenes. Clicks on it never reach the menu row under it.
2. Scroll bars: the global `.unity-scroller` style must not break ScrollViews that hid or styled their bar on
   purpose (dev panel F12/F9, bug report, mod editor, kernel text editor, room graph, settings, save list). Wheel
   and drag still scroll; no element loses width it needed (text wrap, cut-off right column).
3. Hover text: hovering previews a description without moving the game's cursor or sending input to the game;
   leaving the list, a keyboard/pad move, a click, a page change and closing the menu all restore the selected
   row's text. No per-frame allocations or rebuilds while the pointer rests. Check the other menus with
   descriptions (equipment, customize, sphere grid inspector, arena) and say which ones still lack hover text.
4. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/unity.sh check`; then
  `tools/unity.sh test EditMode "FieldMenu|StatusPage|PcMenu|Overdrive|Scroll|ItemsPage|AbilitiesPage|Shop"`.
- Live on x-left with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/menu-chrome-review`: the implementer's
  `--selftest-menu-chrome --devsave=95` run in both looks at 1280x720 and 2625x1347. Look at the pictures yourself.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/menu-chrome-review tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Finish

Write `.scratch/menu-chrome/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`),
line 2 `reviewed head <sha>`, then findings, fixes with commits, checks and pictures, follow-ups and the owner-check
line. Commit it last (`git add -f` for REVIEW.md only) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Long jobs run in the background; wait on their exact PID and keep working. Never end your turn to wait.
- Players only through `tools/xleft.sh`; developer saves only; never `~/.config/unity3d/`; nothing derived from the
  game in git; clean the box after (`--host x-left clean --all`).
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
