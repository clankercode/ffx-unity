ready 2a0134a2e

B530 lua-eval: `tools/lua.sh` runs a throwaway Lua chunk in a hidden dev player, one JSON line out.

Built: `tools/lua.sh` + `tools/lua_eval.py` (one JSON `{"ok","value","log","frames","ms"}` or error+traceback, exit 0/non-zero; `-f`, stdin, `--run`, `--host x-boss|x-left`, session `start|stop|once`); player side `LuaEvalServer.cs`/`LuaEval.cs`/`ModHost.Eval.cs`; native fail-closed exports `ffxu_enable_dev_eval/ffxu_eval_read/ffxu_eval_write/ffxu_eval_base` (B310 shape); docs in dev-tools.md + RULES bullet. CurrentApi untouched (47).

Design: file pair `req.json`→`resp-<id>.json` in the run folder (tmp+rename, 0600) instead of a socket — runs on the main thread at a frame boundary, works over ssh, dies with the run folder. Eval env = existing `Sandbox` applied to a throwaway `Mod` never registered (no Mods row, events, folder, `ffxu.store`; toasts→log line). Fresh Script+env per call; named `session` = plain table kept in memory, data only. Budget via existing ModBudget (default 200 ms, cap 2000). Multi-frame via `ffxu.dev.wait/wait_until` (coroutine resume once per frame; paused→`Step(1)`, running→sleep 8 ms + refresh + state re-read; overall timeout default 10000, cap 120000). Memory reads via the host arena `Mem` path (image-rebased, `is_mapped`-gated, 4096 cap); writes as boundary jobs on the game thread, old→new logged, refused outside a frame boundary. Shortcuts reuse: warp (`RequestMapJump`), win battle (`RequestBattleWin`), speed/pause (`ModRuntime`), step (`FfxGame.Step`), tap (`SelfTestInput.TapIfIdle`), shot (`ScreenCapture` into the run folder).

Key fix found live in tests: a single Lua yield returns **bare** (not tuple-wrapped) from MoonSharp coroutines; the resume loop now handles Tuple/YieldRequest/bare shapes (condition waits step indefinitely, three-shape yield detection).

Checks: native tests exit 0 + clippy clean (incl. one-shot/rebase rule tests); exports verified on the installed plugin (`nm -D`: all four). EditMode brief filter (`LuaEvalTests|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`) **38/38 exit 0** — pins JSON caps/cycles, release gate, budget kill, multi-frame script, boundary-write refusal, no-store/no-toast, session table. Native build+install exit 0; player build linux64 exit 0.

Live (x-boss hidden, devsave 7, transcript values redacted to types):
- `return ffxu.state.party[1].hp` → `{"ok":true,"value":<number>,"frames":1}` exit 0.
- `return ffxu.dev.dump(0x400000, 32)` → `{"ok":true,"value":<string>,"frames":1}` (hex dump of the game image start) exit 0.
- `ffxu.dev.tap("enter"); ffxu.dev.wait(30); return ffxu.state.room` → `{"ok":true,"value":<object>,"frames":31}` exit 0.
- `error("probe-boom")` → `{"ok":false,"error":"eval:(1,5-19): probe-boom",...}` exit 1.
- `--budget 50 'while true do end'` → `{"ok":false,"error":"...stopped: ran longer than its 50 ms budget"}` exit 1.
- Round trip `return 1` ×20 on the live session: **median 94.4 ms**, mean 96.7, min 83.8, max 123.1 (mostly the 60 fps frame wait on the hidden player). Cost when off: structural 0 ms — no component is added without `--lua-eval` in a dev build, and release compiles the install out.

Channel files verified mode 0600. Both boxes cleaned (`xleft.sh clean`: x-boss emptied 277M, x-left nothing). No MCP server, no in-game console UI (brief: not this lane).

Follow-ups: x-left (remote) path is implemented but was not live-tested (local x-boss was); `ffxu.dev.shot` writes the PNG but nothing verified its pixels (no-image lane rule). Reviewer should check the running-step branch's 8 ms sleep cadence on a busy box.
