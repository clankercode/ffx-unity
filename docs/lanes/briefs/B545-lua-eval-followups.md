# B545 lua-eval-followups: the B530 dev channel's open items

Code-only lane (dev tool; no owner check). From BACKLOG "B530 lua-eval" follow-ups.

1. Writes while paused wait ~60 host frames: apply them on the paused frame (or say why they can't be).
2. A 50 ms budget stops at ~65 ms: the budget check must stop within 5 ms of the limit; test it.
3. Session copies truncate arrays past 64: copy them whole up to a documented byte cap, and say when the cap cuts.
4. BattleWinShortcut and StateOverlay still drain `RequestResults()` themselves: move them onto the shared drain so
   no caller steals another's results; a test that two callers each get their own.
5. A real x-left run of the client's ssh path (`tools/lua-eval` or as documented in docs/dev-tools.md).

## Checks

- `tools/unity.sh check`; native tests if native changes (`cargo test` as RULES says); check-test-filter; EditMode with
  `LuaEval|Modding|BattleWin|StateOverlay|AllocationWindowsRuleTests|UiOrderTests`.
- Live on x-boss hidden and once on x-left, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/lua-eval-followups`.
