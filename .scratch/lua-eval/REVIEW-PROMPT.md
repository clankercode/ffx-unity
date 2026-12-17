You are the independent reviewer (and fixer) for lane B530 lua-eval in
/data/projects/ffx-unity-wt/lua-eval (branch lane/lua-eval, ready 2a0134a2e, report 6cbd1bca0).
Work only in this worktree. Merge ffxu-dev first if it moved, and keep both sides.

Read first: docs/lanes/RULES.md, the brief docs/lanes/briefs/B530-lua-eval.md, and .scratch/lua-eval/REPORT.md.
Diff: `git diff ffxu-dev...HEAD` (native abi/core.rs + game.rs, FfxGame/NativeMethods, LuaEval*.cs,
ModHost.Eval.cs, ModRuntime.cs, tools/lua.sh + tools/lua_eval.py, docs).

Review hard, then fix what you find (commit each fix, red test first where it is code):
1. Safety: is the eval channel reachable only in a dev run that asked for it (flag + dev build), never in a release
   build or a normal player? Can a normal mod reach ffxu.dev.* (memory dump, taps)? Are dump ranges bounded and
   checked natively (no read past a mapped region, no crash on a bad address)? Channel files 0600, path contained
   in the run folder, no symlink follow, stale request/response files cleaned.
2. Correctness: the yield/resume shapes (Tuple / YieldRequest / bare), budget stop, error + traceback, frame
   counting, session start/stop/once, a request arriving mid-room-load or while paused.
3. Cost when off: truly nothing per update (no component, no polling, no allocations). Check the code path, not
   only the claim.
4. Tests: do the LuaEval tests fail on the old code / pin the rules (refusal outside dev, budget, error shape)?
5. Checks: tools/unity.sh check; native clippy + tests; `python3 -I tools/check-test-filter.py "<filter>"`, then
   tools/unity.sh test EditMode with the lane's filter plus
   `Modding|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`; one live
   tools/lua.sh round trip on hidden x-boss (FFXU_XLEFT_DIR=/data/shared/ffxu-runs/lua-eval, developer saves only)
   after any code fix, including one refused script.
   PID 2496191 / 1664712 are the owner's players; never touch them.

Rules:
- Never push, never run tools/wt.sh land, never edit the main tree.
- Run players only via tools/xleft.sh. Never use pgrep -f, pkill -f or killall; wait on exact PIDs. Never end your
  turn to wait.
- Developer saves only; never open ~/.config/unity3d/.
- Before each commit: restore any re-saved Settings/*.asset, ProjectSettings/*.asset and Packages/; git add;
  python3 -I tools/check-privacy.py; commit. No attribution lines.
- Clean the boxes at the end.

Finish with .scratch/lua-eval/REVIEW.md:
- line 1 `land`, `land with follow-ups` or `do not land`;
- line 2 `reviewed head <sha>`;
- then findings, fixes (with commits), checks with numbers, an "Implementer quality (muse-ember-1.1 trial)" section
  (what the lane did well and badly), follow-ups, and an owner-check paragraph (or "no owner check: dev tool").
Commit it last with `git add -f`, SendMessage "main" the first line plus the head sha and the filter you ran, and
stop.
