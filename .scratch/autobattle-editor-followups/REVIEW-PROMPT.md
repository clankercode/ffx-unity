You review lane B544 autobattle-editor-followups in /data/projects/ffx-unity-wt/autobattle-editor-followups (branch
lane/autobattle-editor-followups, head 441179bfd: code 0f870debc + the REPORT). Work only in this worktree. Effort: high.

Read docs/lanes/RULES.md, the brief docs/lanes/briefs/B544-autobattle-editor-followups.md and
.scratch/autobattle-editor-followups/REPORT.md. Then review `git diff ffxu-dev...HEAD`. Fix what you find (commit each
fix with a test that fails before it), and review it for:

1. (d) Rule index (mods/smart-autobattle/lib/ruleindex.lua, rules.lua): does `Rules.decide` give the same rule in the
   same order as the old scan in every case, including "any" rules mixed with per-character rules, rules added, removed,
   moved or disabled in the editor, profile switches, and a rule whose character is edited in place? The REPORT says
   in-place edits are missed. Find every path that changes `app.rules` (editor, profile load, defaults, Lua API). Each
   one must rebuild or invalidate the index; fix any that don't. Prefer one choke point over many call sites. Is the
   fixed-seed equivalence test strong enough? Plant a wrong order (an "any" rule after a character rule it should
   precede) and check that the test catches it.
2. Lead note: after merging B523's post-land fix, the lane rewrote 3 of its own rule-index test bounds ("resumes
   counted against a turn's fixed ones", the "floor" turn bench, "stop at the walk's first ask"). It also changed
   B379's toast census in ModdingToastFitTests (it now follows ModStopToast.SayToast and pins SayToast/SayModToast to
   one caller each). Check that none of these proves less than before: plant a regression for each and confirm it fails.
   Check that B523's `B523PostlandWorstProfileResumesAreMeasured` is untouched (`git diff ffxu-dev...HEAD` on its file).
3. (f) One notice per budget stop (ModStopToast.cs, Ui.cs, ModRuntime.cs, ffxu.uss): the box or the feed, never both;
   it names the mod and wraps, never "...". What happens when two mods are stopped at once, when the same mod is
   stopped twice in a few seconds, on a room change or battle end while the box is up, in Classic look, and at 4:3 /
   UI 150%? Does the box sit clear of the boss bars, the minimap and the FPS HUD? Any per-frame allocations (UI rules:
   no strings built per frame)? The REPORT's known gap is "before the game's UI has its box, a stop still goes to the
   feed's cut row". Is that a real path in play (a stop during boot or a load)? Fix it if it's cheap.
4. (i) SelfTestGameOver: does it fire only on a real game over (not on a scripted loss the story expects, a flee, or
   the results screen)? Is the FAIL line's battle id right? The REPORT says other battle self-tests don't use it yet:
   list them. Wire them in only if that's a small change.
5. Timing: B523's wall-clock asserts (B523WorstProfile... < 50 ms, SmartAutobattle2ReviewBudgetTests < 25 ms) are known
   load flakes, owned by lane B557 wallclock-tests. Don't loosen them here. If they fail in your run, rerun them alone
   and report both results.

Checks:
- `tools/unity.sh check`; `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"`; `tools/unity.sh test
  EditMode "SmartAutobattle|Modding|LuaApi|ModWindows|AllocationWindowsRuleTests|UiOrderTests"` plus any class you
  touch. Report total/passed/failed/skipped from the result XML.
- One live check of the stop notice through `tools/xleft.sh` (x-left first), developer saves only, with
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/review-autobattle-editor-followups`. If you change the toast, take a still and
  say where it is. Clean your run folders afterwards.

Rules: never push, never run tools/wt.sh land, never edit the main tree (/data/projects/ffx-unity). Never open
~/.config/unity3d/ or owner saves. Never use pgrep -f/pkill -f/killall; kill only PIDs you started. Before each commit,
restore any re-saved Settings/*.asset and ProjectSettings/*.asset, run `git checkout -- unity/FFXUnity/Packages/`, then
git add, then `python3 -I tools/check-privacy.py`, then commit with no attribution lines. Merge ffxu-dev if it moves.

Finish by writing .scratch/autobattle-editor-followups/REVIEW.md:
- line 1: `land`, `land with follow-ups` or `do not land`;
- line 2: `reviewed head <sha>`;
- then findings, fixes with commits, checks with numbers, follow-ups, and an owner check line (what the owner should
  try in a build, or "none").
Commit it last with `git add -f`. The working tree must be clean afterwards (`git status --porcelain
--untracked-files=no` prints nothing). Send the first line of REVIEW.md, the head sha and the filter you ran to
"ffx-unity" with SendMessage, then stop.
