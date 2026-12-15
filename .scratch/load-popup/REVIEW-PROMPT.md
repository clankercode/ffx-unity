# Review and fix B390 load-popup (agy Gemini 4 Neon, high)

You own the independent review of lane B390 in `/data/projects/ffx-unity-wt/load-popup` (branch `lane/load-popup`).
The implementer reported `ready 72f2706b1` (head 62e274d78); its report is `.scratch/load-popup/REPORT.md`; the brief
is `docs/lanes/briefs/B390-load-popup.md` (read the owner's request quoted there). The diff is
`git diff ffxu-dev...HEAD` (`AnywhereLoadView`, `ffxu.uss`, `SaveRules`, `SaveLibrary` MP, `Ui.cs`, the self-test,
`AnywhereLoadPopupTests`).

The lane's changes: (1) every confirm on the saves pages is a popup over the page (heading, wrapped note, buttons),
the page never changes size; (2) a mouse-opened popup puts its default button's centre under the pointer, clamped;
the opening click's release is ignored; (3) a row double-click opens the load popup under the cursor, or loads at once
where nothing can be lost (title Load); (4) Back is gone from the action bar, an [×] top right leaves the page;
(5) bigger, aspect-fitted pictures; a details header, Play time / Gil bar and a Name / S.Lv / HP / MP party table.

## Do

1. Merge `ffxu-dev` into the lane if it is behind, and commit the merge.
2. **Owner's flow.** Double-click a row then click once more in the same spot loads; two double-clicks load; clicking
   several times fast never loads twice, never loads the wrong save, never leaves a popup open over a load in
   progress. A stray release or a click that lands while the list is scrolling can't confirm. Check every popup
   (load, overwrite, delete, rename with its name box, keep-as-save) in all 4 entry points (title Load, Esc › Saves,
   the save sphere screen, game-stopped recovery).
3. **Refusals.** Every load refusal still refuses (`_loadReason`, damaged saves, `SaveRules.Refusal`, B148's battle,
   blitzball, name entry, game over), including the instant double-click load on the title. "Nothing can be lost" must
   be exactly true where it skips the popup.
4. **Keys and pad.** Left/Right/Tab, C/Enter/pad A, X/Esc/pad B and mouse-back cancel only the popup first, then
   leave; focus returns to the row; [×] reachable by mouse; no key does two things. Both looks.
5. **Layout.** 16:9, 21:9, 4:3, short windows, UI scale 1-2: no panel size change, popup inside the screen, the note
   no wider than the heading or button row, the party table aligned (4 members, long names, MP missing), the
   empty/damaged cards. In the lane's shot `mouse-popup-under-cursor.png` the popup covers the "Anywhere" tab and the
   top of the list: judge whether that is acceptable or should be nudged (it must still put Load under the pointer).
6. **Cost.** No per-frame allocation or layout work while the page is open and idle, or while the popup is open.
7. **Pictures.** Look at the lane's shots and take your own of each screen with and without the popup in both looks
   at 16:9 and 21:9; say what each shows.
8. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/unity.sh check`;
  `tools/unity.sh test EditMode "SavesMenu|SaveOrder|PcSettings|AnywhereLoad|LoadAnywhere|Save|UssStyleSheet"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/load-popup-review`, developer saves only
  (`--selftest-load-popup=shots|mouse|keyboard --devsave=7`, `--selftest-saves-menu --devsave=7`).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/load-popup-review tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Finish

Write `.scratch/load-popup/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`), line 2
`reviewed head <sha>`, then findings, fixes with commits, checks and follow-ups. Commit it last (`git add -f` for
REVIEW.md only, then commit it), then stop. Clean your run folders on both boxes.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Read-only: `upstream/`, ffx-rust, ff33, the game folder. Never open `~/.config/unity3d/` or any owner save; never
  load or copy an owner report's saves.
- Long jobs run in the background; wait on their exact PID and keep working. Don't end your turn while jobs run.
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded. No subagents.
- Players only via `tools/xleft.sh`; `--exclusive` (windowed runs only) at most 300 s.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
