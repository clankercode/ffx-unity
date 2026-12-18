You are the independent reviewer (and fixer) for lane B523 smart-autobattle-2 in
/data/projects/ffx-unity-wt/smart-autobattle-2 (branch lane/smart-autobattle-2, ready 22ae33440, report 39ba978fb).
Work only in this worktree. Merge ffxu-dev first (it moved), keep both sides. Lane B524 auto-run-until (in review now)
edits the same mod (main.lua, mod.toml, docs/modding.md) and bumps the mod API 48 → 51; B523 keeps 48. Note the
expected reconciliation in REVIEW.md; don't take B524's changes.

Read first: docs/lanes/RULES.md, the brief docs/lanes/briefs/B523-smart-autobattle-2.md, and
.scratch/smart-autobattle-2/REPORT.md. Diff: `git diff ffxu-dev...HEAD`.

Lead's picture check (done; stills in .scratch/smart-autobattle-2/live3/shots/): the panel reads well; "Auto-revive: on"
and the new default rules are there. Two findings to fix, both in the class (every mod window/list, not one row):
- long quick-rule labels are cut mid-word at the panel's right edge ("(malboro_sv", "(demonolitl"): ellipsize or wrap
  them cleanly, never a hard cut;
- after a drag (defaults_drag_cla.png) the panel's last row slides under the party HUD panel: the window must stay clear
  of the party panel or sit above it (B464 follow-up h).

Review hard, then fix what you find (commit each fix, red test first where it is code):
1. The budget-stop class: compiled `when` terms, per-turn aggregates, sliced decide/redraw. Can any profile still hit the
   budget? Measure the worst default-profile turn; no per-update allocation.
2. Auto-revive (`lib/std.lua`): Phoenix Down first, Life only at 1 MP; what if no item and no MP, several KO'd at once,
   Zombie, an aeon on the field, a boss that forbids items? It must never waste a turn looping.
3. The default-profile Malboro/Demonolith/Qactuar rules: do they read the game's own monster ids, and do they stay out of
   the way elsewhere?
4. The harness settle gate / Step-before-held-turn fixes (7dd9930ce/22ae33440): are they right, or do they hide a
   product bug?
5. Tests: do the new tests fail on the old code?
6. Checks: tools/unity.sh check; `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"` starting from
   `SmartAutobattle|Modding|LuaApi|ModWindows|CaptureFloat|AbilitiesUnlearn|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|StaticTablesGuard`
   (widen it if needed), then tools/unity.sh test EditMode with it. Write the final filter to
   .scratch/smart-autobattle-2/filter.txt. After any code fix, rerun the `defaults` self-test on x-left
   (FFXU_XLEFT_DIR=/data/shared/ffxu-runs/smart-autobattle-2, devsave 110) and save stills of both looks plus one after a drag.
   PIDs 2496191 and 1664712 are the owner's players; never touch them.

Rules:
- Never push, never run tools/wt.sh land, never edit the main tree.
- Run players only via tools/xleft.sh. Never use pgrep -f, pkill -f or killall; wait on exact PIDs. Never end your
  turn to wait.
- Developer saves only; never open ~/.config/unity3d/.
- Nothing of the game in git: `git diff --name-only ffxu-dev...HEAD` holds no picture, frame, clip or dump.
- Before each commit: restore re-saved Settings/*.asset, ProjectSettings/*.asset and Packages/; git add;
  python3 -I tools/check-privacy.py; commit. No attribution lines.
- You can't look at images yourself: describe each new still in REVIEW.md (what it should show) and the lead will look.
- Clean both boxes at the end.

Finish with .scratch/smart-autobattle-2/REVIEW.md: line 1 `land`, `land with follow-ups` or `do not land`; line 2
`reviewed head <sha>`; then findings, fixes (with commits), checks with numbers, an "Implementer quality (muse-ember)"
section, follow-ups, an owner-check paragraph, and the paths of new stills. Commit it last with `git add -f`. Your final
answer is the hand-off: REVIEW.md's first line, the head sha and the filter. Send that to "ffx-unity", then stop.
