You are the independent reviewer (and fixer) for lane B542 auron-menu-arm in
/data/projects/ffx-unity-wt/auron-menu-arm (branch lane/auron-menu-arm, ready dc7e450d1, report c3a5c4f07). Work only
in this worktree. Merge ffxu-dev first if it has moved, keeping both sides.

Read first:
- docs/lanes/RULES.md
- docs/lanes/briefs/B542-auron-menu-arm.md
- .scratch/auron-menu-arm/REPORT.md
- the diff: `git diff ffxu-dev...HEAD` (HiddenParts, MenuFigure, PartyPickerStage, LoadingView, StateView3D,
  MenuFigureTests, docs/cloth.md; about 200 lines)

The lead has already checked the pictures (.scratch/auron-menu-arm/sheet-chooser-auron.png and
sheet-field-party.png). In the party chooser Auron's free arm now hangs out of the coat in both looks, and the field
view still shows his arm tucked in the coat.

Review hard, then fix what you find. Commit each fix, with a red test first where the fix is code.

1. **The rule.** Menu figures now hide parts by the pose set they play (battle idle shows the free arm, field idle
   the tucked arm). Is that how the game decides, for every character, or only right for Auron? Check the other
   party members and any aeon or guest figure the menus can show. Is anything shown with no arm at all, or with
   both arms, in any menu (chooser, reserve portraits, loading-screen party, status/equip pages, Classic look)?
2. **StateView3D.** It changed, and it draws the field. Prove the field and battle drawing are unchanged (the
   lane's field sheet plus a test or byte-equal check). No per-frame allocation or new per-frame work.
3. **Tests.** Do the new MenuFigure tests fail on the old code? Do they check the real part tables, or only a stand-in?
4. **Checks.**
   - Run `tools/unity.sh check`.
   - Run `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"`, starting from
     `MenuFigure|PartyPicker|HiddenParts|Portrait|ReserveIdle|LoadingView|StateView3D|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|StaticTablesGuard`.
     Widen it if it needs to.
   - Run `tools/unity.sh test EditMode` with that filter, and write the final filter to
     .scratch/auron-menu-arm/filter.txt.
   - After any code fix, rerun the party-chooser self-test on x-boss, hidden, on a developer save, and take one
     after still of Auron in the chooser.
   - PIDs 2496191, 1664712 and 3191551 are the owner's players. Never touch them.

Rules:
- Never push, never run tools/wt.sh land, and never edit the main tree.
- Run players only through tools/xleft.sh. Never use pgrep -f, pkill -f or killall; wait on exact PIDs.
- Never end your turn to wait for something.
- Use developer saves only, and never open ~/.config/unity3d/.
- Nothing from the game goes in git: `git diff --name-only ffxu-dev...HEAD` must list no picture, frame, clip or
  dump.
- Before each commit:
  1. restore any re-saved Settings/*.asset, ProjectSettings/*.asset and Packages/;
  2. git add;
  3. python3 -I tools/check-privacy.py;
  4. commit, with no attribution lines.
- Clean both boxes at the end.

Finish by writing .scratch/auron-menu-arm/REVIEW.md:
- line 1: `land`, `land with follow-ups` or `do not land`;
- line 2: `reviewed head <sha>`;
- then:
  - findings;
  - fixes, with their commits;
  - checks, with numbers;
  - an "Implementer quality (Opus)" section;
  - follow-ups;
  - an owner-check paragraph: in the party chooser (and reserve portraits), Auron's free arm hangs out of his coat
    sleeve with a relaxed hand, in both looks; walking in the field, his arm is still tucked in the coat;
  - the paths of any new stills.

Commit REVIEW.md last, with `git add -f`. Your final answer is the hand-off: the first line of REVIEW.md, the head
sha and the filter you ran. Send it to "ffx-unity", then stop.
