You are the independent reviewer (and fixer) for lane B546 save-in-cutscene in
/data/projects/ffx-unity-wt/save-in-cutscene (branch lane/save-in-cutscene, ready d21dd8d97, head 0219122ed).
Work only in this worktree. Merge ffxu-dev first if it has moved, keeping both sides.

Read first:
- docs/lanes/RULES.md
- docs/lanes/briefs/B546-save-in-cutscene.md
- .scratch/save-in-cutscene/REPORT.md
- the diff: `git diff ffxu-dev...HEAD`. It touches:
  - native abi/saves.rs (+314), saves/load.rs, abi/core/tests.rs
  - FfxGame.Saves.cs, SaveLibrary.cs, SaveRules.cs
  - AnywhereLoadView.cs, Ui.cs
  - SaveInCutsceneTest.cs (new self-test), SavesMenuTests.cs
  - docs/dev-tools.md

Review hard, then fix what you find. Commit each fix, with a red test first where the fix is code.

1. **Against the brief.** An Anywhere save made during an in-engine cutscene (code 7) must load back to the same room,
   story and party at the room's entrance, and every entry point must say so the same way: F6, F12 Save now, Esc ›
   Saves, the Quit page, and mods' request_quick_save. Check:
   - **The native rule:** which states count as "a scripted event that owns the screen in a playable room". Can it say
     code 7 where saving is unsafe? Cases:
     - mid room change;
     - mid battle transition;
     - FMV playing;
     - blitzball;
     - name entry;
     - sphere-grid / airship / save-sphere screens;
     - game over;
     - a cutscene that teleports the party between rooms;
     - the sphere return point.
     The lane only rule-tested the last few; go through them in the code and add rule tests where they are missing.
   - **Loading at the entrance replays the event.** Can it ever give a story flag or an item twice? Or skip a flag the
     scene sets before its first frame, so the story soft-locks? Name the mechanism that prevents this.
   - **One rule, not five copies.** Is SaveRules the only place the code-7 text and permission come from? Grep every
     caller.
   - **B14 title save code fix (d4ca41d0a).** Is it right for every title path: first boot, after Quit to title, and
     after a load fails?
2. **The lead's finding.** `stills/cutscene-save-22-page-prompt.png`: the "Load Q-4?" dialog is very narrow. Its body
   wraps to seven lines of one or two words ("Leaves this / cutscene; / progress since / your last save is / lost. The
   save / resumes at the / room's entrance."). Fix the class: the confirm dialog should size to its text up to a sane
   width at every window size, for every caller of that dialog, not only this one. Add a layout test that fails on the
   old dialog. The other stills read right:
   - the toast "Quick saved: Q-3 · The save resumes at the room's entrance." does not cover the subtitle;
   - the Saves page details say "Made in a cutscene: it loads at the room's entrance, where the scene starts over.";
   - the "-again" shots show the scene replaying with no cover.
   Describe each still you retake in words.
3. **Tests.**
   - Do the new tests fail on the old code? Revert the fix commits in a scratch copy and name the tests that go red.
   - Do they test the real SaveRules / native rule, not copies?
   - Is there any allocation per update in the new rule path (SaveRules called every frame by the HUD/menu)?
4. **Checks.**
   - Native: `tools/native.sh` clippy and `cargo test` as RULES says (saves.rs changed).
   - `tools/unity.sh check`.
   - `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"`, starting from the brief's
     `SaveRules|SavesMenu|SaveAnywhere|LoadAnywhere|QuickSave|AllocationWindowsRuleTests|UiOrderTests` (widen it for
     the dialog class and the self-test, and add `QuitCodes|SelfTestRetapGuard|FloatSortGuard`).
   - `tools/unity.sh test EditMode <filter>`. Write the final filter to .scratch/save-in-cutscene/filter.txt.
   - Live: run on **x-left** first (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/review-save-in-cutscene tools/xleft.sh
     --host x-left ...`), with the lane's self-test on developer saves 6 and 22, after your fixes. Retake the prompt
     still. Use x-boss (hidden) only if x-left's slots are full.
   - PIDs 2496191, 1664712, 3191551 and 3437089 are the owner's players. Never touch them.

Rules:
- Never push, never run tools/wt.sh land, and never edit the main tree (/data/projects/ffx-unity).
- Run players only through tools/xleft.sh. Never use pgrep -f, pkill -f or killall; wait on exact PIDs.
- Never end your turn to wait for something: poll logs yourself (sleep, then tail) in the same turn.
- Use developer saves only, and never open ~/.config/unity3d/.
- Nothing from the game goes in git: `git diff --name-only ffxu-dev...HEAD` must list no picture, frame, clip or
  dump.
- Before each commit:
  1. restore any re-saved Settings/*.asset and ProjectSettings/*.asset, and run
     `git checkout -- unity/FFXUnity/Packages/`;
  2. git add;
  3. python3 -I tools/check-privacy.py;
  4. commit, with no attribution lines.
- Clean your run folders on both boxes at the end.

Finish by writing .scratch/save-in-cutscene/REVIEW.md:
- line 1: `land`, `land with follow-ups` or `do not land`;
- line 2: `reviewed head <sha>`;
- then:
  - findings;
  - fixes, with their commits;
  - checks, with numbers;
  - an "Implementer quality (glm-5.4)" section;
  - follow-ups;
  - an owner-check paragraph (what the owner can try in a build);
  - the paths of any new stills.

Commit REVIEW.md last, with `git add -f`. Your final answer is the hand-off: the first line of REVIEW.md, the head
sha and the filter you ran. Send it to "ffx-unity" with SendMessage, then stop.
