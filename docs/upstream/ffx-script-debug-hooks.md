# Proposed ffx-script change: optional debugger observer hooks in `Script_Run`

`ffx-script-debug-hooks.patch` applies to the pinned ffx-rust revision (`0bdfabe`), after
`ffx-host-resource-leak.patch` and `ffx-sound-mix-buses.patch`. Written by lane B73 (atel-breaks),
2026-12-06. FFXU carries it (`carried-patches.txt`); no change has been applied to the submodule.
Whether to offer it upstream is the owner's call.

## Why

FFXU's Atel script debugger (`~` › **Atel scripts**) needs to break when story progress
(`g_SaveData + 0x0bec`, `u16`, storage 0 offset `0x0a00`) or any watched storage-0 variable changes
and report the exact controller, worker, entry, and PC offset (or native function ID) that wrote it,
as well as pause cleanly when an opcode `0x40` breakpoint hits and restore written `0x40` bytes
before a controller is torn down on a room change.

Because `ffx-script`'s Rust-ported `Script_Run` (`crates/ffx-script/src/vm/bridge/run.rs`) calls
`script_store_var`, `breakpoint`, and native dispatch directly in Rust rather than through
`ffx-host`'s `Table`, chaining guest addresses inside that path never fires. A tiny observer module
in `ffx-script` exposes the missing seam while staying completely silent and zero-overhead when
unarmed.

## What the patch does

- **New module `ffx_script::vm::bridge::debug_hook`:**
  - `set_watch(Option<(u32, u8)>)` / `watch_target()`: arms a guest address + byte width (`1 | 2 | 4`)
    behind relaxed atomics (`WATCH_ADDR == 0` when unarmed).
  - `set_breaks_active(bool)` / `breaks_active()`: marks whether external opcode-`0x40` breakpoints
    are active (`false` when none are set).
  - `set_event_hook(Option<EventHook>)`: receives `DebugEvent::WatchWrite` (controller, worker,
    entry, level, PC, code offset, address, width, old/new value, optional `native_id`) and
    `DebugEvent::BreakpointHit` (controller, worker, entry, level, PC, code offset, `saved_byte`).
  - `set_ctrl_remove_hook(Option<CtrlRemoveHook>)`: runs inside `atel_remove_ctrl_work` before
    `ctrl::FLAGS` bit 0 is cleared so written `0x40` bytes are restored while the script block is
    still valid.
- **In `crates/ffx-script/src/vm/bridge/run.rs`:**
  - Store opcodes (`0x20`/`0x21`/`0x23`/`0x24`) and native calls (`0x35`/`0x58`, extracted into
    `execute_native` so early `Next::Stay` returns are covered too) check `watch_target()`. When
    unarmed: one relaxed atomic load, no extra memory reads, no locks. When armed: read before and
    after; emit `DebugEvent::WatchWrite` only when the value actually changed.
  - `breakpoint` (opcode `0x40`): when `breaks_active()` is false, behavior is identical to upstream.
    When active: emits `DebugEvent::BreakpointHit` on a hit; ignores secondary `AtelExecCtrlEvent`
    passes (`r.mode == 3`) after an earlier pass already halted the controller so `e + 0xf = 1` is
    not consumed before the frame boundary; and suppresses re-breaking on subsequent poll frames of
    the same multi-frame native (`level + 0x1e != 0`) after stepping over a hit.
- **In `crates/ffx-script/src/vm/bridge.rs`:**
  - Exports `pub mod debug_hook;` and calls `debug_hook::notify_ctrl_removed(mem, i)` at the entry
    of `atel_remove_ctrl_work` (one relaxed atomic load when `breaks_active()` is false).

Changed: `crates/ffx-script/src/vm/bridge/debug_hook.rs` (+492, including 4 unit tests),
`crates/ffx-script/src/vm/bridge.rs` (+2), `crates/ffx-script/src/vm/bridge/run.rs` (+106 / -42).

## Tests

`vm::bridge::debug_hook::tests` (4 tests):
- `watch_reports_matching_store_and_ignores_other_stores`: a store to the watched address reports
  the exact controller, worker, entry, PC, offset, and old/new value; a store elsewhere does not.
- `watch_reports_native_write_with_native_id_and_silent_when_unarmed`: silent when unarmed; reports
  the exact `native_id` and PC when armed.
- `breakpoint_emits_hit_and_executes_replaced_instruction_once_on_resume`: hits `0x40` before the
  replaced instruction executes, leaves `e + 0xf = 1` intact across a `mode == 3` secondary pass,
  and executes the replaced instruction exactly once on resume.
- `ctrl_remove_hook_runs_before_ctrl_flags_are_cleared`: `atel_remove_ctrl_work` invokes the hook
  while `ctrl::FLAGS` bit 0 is still set and restores the replaced byte.

With all three carried patches applied:
- `cargo test -p ffx-script`: 9 unit + 3 game-data passed, 0 failed.
- `cargo clippy -p ffx-script --all-targets -- -D warnings`: clean.

## Dropping it

Drop it when upstream `ffx-script` provides equivalent store/native watch and breakpoint/ctrl-remove
observer hooks on `Script_Run` and `atel_remove_ctrl_work`. FFXU's `native/ffx-unity-core/src/atel_breaks.rs`
is the only user.
