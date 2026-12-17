# B530 lua-eval: run a throwaway Lua script in a running player with one command

Owner request (2026-12-18): agents need a quick way to run temporary Lua against a running game: probe memory, read
or change game state, try an API call. It should be one command that returns the result in one call, like an MCP tool
but a small script is fine, and it must not leave mod folders behind.

## Why mods' live reload is not enough

Today, running a probe means writing a mod folder with `mod.toml` and `main.lua` into the mods folder, waiting for the
watcher (debounce plus a poll), reading the answer out of the player log, then deleting the folder. That is slow and
leaves files behind if an agent forgets to clean up. Nothing comes back to the caller, and the mod sandbox can't read
game memory.

## What to build

1. **The command (agent side).** `tools/lua.sh` (a Python script under it is fine):
   - forms: `tools/lua.sh [--host x-boss|x-left] [--run DIR] 'return ffxu.state.room()'`, `-f probe.lua`, or stdin;
   - prints one JSON object and exits 0 on success, non-zero on an error or timeout:
     `{"ok":true,"value":...,"log":[...],"frames":N,"ms":T}` or `{"ok":false,"error":"...","traceback":"..."}`;
   - `value` is the script's return values converted to JSON: tables become objects or arrays, with a depth and size
     cap, and cycles marked;
   - works against a hidden player that `tools/xleft.sh` started, on x-boss or x-left. The connection must carry no
     secrets and no paths outside the run folder.
2. **A player that stays up.** A way to start a player for a session and stop it later. Without it, each eval would
   pay a boot.
   - Shape: `tools/xleft.sh ... --session NAME`, or `tools/lua.sh start|stop`, with any devsave and room flags.
   - It must still be bounded: an idle timeout ends it, it is killed by its recorded PID, and it is cleaned with the
     run folder.
   - One command should also exist that boots, runs a script, prints the result and quits, for one-off probes.
3. **The player side (dev builds only).**
   - It listens only when started with a flag such as `--lua-eval`, on a channel the run folder owns: for example a
     unix socket or a request/response file pair in that folder, mode 0600.
   - It is never on in a release player: compile it out under `FFXU_RELEASE`, as `--battle-win` is (lane B310's
     `BuildFlavor.IsDev`), and add a test that pins this.
   - Each request runs once, on the main thread at a frame boundary, in a fresh throwaway environment. It is not a mod:
     no folder, no Mods page row, no `ffxu.store`, no toasts. Nothing of it is kept after the reply.
   - That environment has every `ffxu.*` API at the current version, read and write, as a mod would see it, without
     taking a mod API number. Leave CurrentApi alone; API numbers 48-50 are taken by other lanes.
   - An optional `--session NAME` on the command keeps one plain table across calls, held in memory only.
   - Time: the budget is larger than a mod's (say 200 ms by default, `--budget MS` up to a cap) and still killable.
   - A script may also span frames: it can yield to wait N frames or until a condition holds (a coroutine stepped
     once a frame), up to `--timeout`, so "press confirm, wait 30 frames, read X" is one call.
   - `print` and `ffxu.log` lines during the call come back in `log`.
4. **Developer helpers inside eval only** (`ffxu.dev.*`, never offered to mods):
   - **Memory reads:** typed reads of the game's memory: u8/u16/u32/i32/f32/bytes at an address or a known symbol,
     plus a hex dump. They must go through FFXU's existing native read path; find what is there before adding to it.
   - **Memory writes:** a write with the same typing, applied at the frame boundary. Each write is logged with its
     old and new value.
   - **Shortcuts:** the developer actions that already exist (warp, win battle, set speed, pause/step, screenshot to
     the run folder) as one-line calls, reusing the F12 and operations-menu code rather than copying it.
5. **Documentation:** a `docs/dev-tools.md` section and a short "probe with lua.sh" pattern in
   `docs/lanes/RULES.md`, with three worked examples: read the party's HP, read a memory range, and press-wait-read.

## Constraints

- Dev builds and the flag only. A release build, or a dev build without the flag, opens no socket or file channel
  and costs 0 ms a frame: measure this.
- Players only through `tools/xleft.sh`. Developer saves only; never open `~/.config/unity3d/`.
- Nothing game-derived in git, and no example output from the game in the docs.
- The mod sandbox rules stay as they are for real mods. Eval is a separate environment, not a loosened mod.
- Keep each request's work bounded: one script cannot hold the game longer than its budget allows.

## Checks

- `tools/unity.sh check`, and native tests plus clippy if native changes.
- `python3 -I tools/check-test-filter.py`, then `tools/unity.sh test EditMode` with the filter it accepts, including
  `AllocationWindowsRuleTests|UiOrderTests`.
- Tests, written before the code they cover:
  - JSON encoding of return values (nested tables, cycles, the caps);
  - the release gate;
  - the budget kill;
  - a multi-frame script;
  - a write that is refused outside a frame boundary.
- Live, on x-boss hidden with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/lua-eval` and devsave 7:
  - start a session, run the three documented examples, run a script that errors, run one over budget, then stop;
  - put the transcript of the commands and their JSON (with game values redacted to their types) in REPORT.md;
  - time one round trip (median of 20).
- Clean the boxes at the end.

## Not this lane

- No MCP server; a script is enough. An MCP wrapper can come later on top of `tools/lua.sh`.
- No in-game console UI.
