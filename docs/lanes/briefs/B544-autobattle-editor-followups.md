# B544 autobattle-editor-followups: code follow-ups from B464 (BACKLOG d, f, i)

Code-only lane. From BACKLOG "B464 autobattle-editor" and the lane's REVIEW.md follow-ups (ticket log /
`.scratch/landed/autobattle-editor/`).

1. (d) `Rules.decide` is O(rules) per turn: index the rules by character (and by "any"), keep the same order and
   results. A test that the indexed decision equals the old scan for randomised rule sets (fixed seed).
2. (f) A budget stop shows no toast: when the host stops the Smarter Autobattle mod for its budget, say so on screen
   (the host's mod toast), once, naming the mod.
3. (i) The self-test on devsave 7 waits its whole timeout on a GAME OVER: fail at once with a FAIL line naming the
   save's battle.

Lane B523 smart-autobattle-2 is not landed yet and edits the same mod: keep your changes small and in their own
functions/files, and merge ffxu-dev before ready.

## Checks

- `tools/unity.sh check`; check-test-filter; EditMode with `SmartAutobattle|Modding|LuaApi|ModWindows|AllocationWindowsRuleTests|UiOrderTests`.
- One live run on x-boss hidden, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/autobattle-editor-followups`, developer saves only.
