# Table hooks skipped by direct Rust calls in ffx-rust / ffx-script

Lane B255 (`hook-census`) audited every `Table::chain` / `Table::wrap` / `Table::register`
site in `native/ffx-unity-core/src/` against pinned `upstream/ffx-rust` (`0bdfabe`).

## The mechanism

`ffx-host`'s `Table::chain` intercepts calls that enter the function table (`Exec::call` /
`ffx_bridge::route`). Two patterns in `ffx-rust` run the same game function in Rust while
leaving its `Table` entry registered, so a hook chained at that address silently misses
some or all callers:

1. **`ffx-script`'s `call_int` / `native::find` shortcut (`ffx-script/src/vm/bridge/run.rs:244-249`).**
   When a script invokes a native, `call_int` looks up the handler address in `native::find`
   and calls the Rust function directly, bypassing `host.call(f, ...)` (and therefore the
   `Table` entry at `f`). B254 hit this on `Native_016f_BackupEventJump` (`0x0085c430`);
   B255 found the same on `Native_MsgOpen` (`0x00858b50`, `native_msg.rs:769`, also called
   directly from `native_msg_show_wait` at `native_msg.rs:341`), where only `reward_window`
   (`native_move.rs:4904`) and `ffx-menu/src/msg.rs:355` still routed through the table.
2. **Intra-crate direct Rust calls between ported functions.**
   Ported Rust functions sometimes call another ported function directly in Rust instead of
   through `host.call` / `call_sym`, skipping any `Table::chain` installed at the callee:
   - `TOIsMessageStatus3Pressed` (`0x008b8530`, `ffx-system/src/window.rs:267`) calls
     `message_status` directly instead of `TOGetMessageStatus` (`0x008b7ca0`).
   - `TOControlMessageWindowForMenu` (`0x008ab9a0`, `ffx-system/src/window.rs:1292`) calls
     `control_pad_status` directly instead of `TOGetControlPadStatus` (`0x008b6b70`).
   - `AtelExecCtrlEventInit` (`0x008677a0`, `ffx-script/src/vm/bridge/helpers.rs:4615`)
     calls `atel_windows_busy` directly instead of `Atel_WindowsBusy` (`0x0086c8b0`).
   - `AtelDecodeCommand` (`0x008641c0`, `helpers.rs:1095`, used by `ffx-battle/src/atel.rs:56`)
     and `Atel_CtrlStart` (`0x008683e0`, `helpers.rs:1066`) call `run::script_run` directly
     instead of `Script_Run` (`0x008641e0`).
   - `Atel_CtrlStart` (`0x008683e0`, `helpers.rs:1073`), `Atel_RequestBattleEndEntries`
     (`0x0086e8d0`, `helpers.rs:4011`), `AtelInitBasicWork` (`0x0086cb00`,
     `helpers.rs:7521`), and `AtelExecReturn` (`0x008691d0`, `signal.rs:613`; also reached from
     `AtelExecReturn2` `0x00869350`, `helpers.rs:2787`, which ffx-battle calls) call
     `signal::atel_decode_signal` directly instead of `AtelDecodeSignal` (`0x008653f0`).
   - `Ch_BlkGetHandle` (`ffx-chara/src/handle.rs:1393,1401`) calls
     `crate::sys::bridge::ch_read_sync` directly instead of `Ch_ReadSync` (`0x0082a5e0`).
   - Previously noted in `atel_stall.rs`: `atel_exec` / `atel_menu_exec` call
     `atel_exec_ctrl_works` directly instead of `0x008688f0`.

## Decision for the owner

**Recommended: ask upstream for option 2; carry no FFXU patch meanwhile.**

1. **Respect chains in `ffx-script`'s `call_int`** (fixes the script-VM class at its root):
   when `f` has a `Port::Chain` (a fast bitset check in `Table`), `call_int` calls
   `host.call(f, ...)` instead of the `native::find` shortcut. Unhooked natives keep the fast
   path. This would have prevented B254 and the `Native_MsgOpen` miss.
2. **Document the rule in `ffx-host` / `docs/hooking.md`**: a chain does not catch script
   natives dispatched through `native::find` or a ported function's direct Rust call to
   another ported function. The intra-crate calls (pattern 2) stay that way upstream; they are
   ordinary Rust and not worth routing through the table.

Until then FFXU hooks the address the port actually reaches (B255's five fixes, plus B264's
chains on `AtelInitBasicWork` `0x0086cb00` and `AtelExecReturn2` `0x00869350` in
`atel_shadow.rs`, closing the remaining opt-in `--shadow` decode coverage gap). The census
(`--hook-census` / `FFXU_HOOK_CENSUS=1`) shows any hook that stays at 0 in a run that
should reach it.

`CDfileSize_CD` (`0x0076c320`) needs no upstream change. PC runs with `HDD_MODE == 0` and
asks `CDfileSize_PC` (`0x00a428a0`), as `ffx-host/src/mods.rs:420` says. FFXU dropped its
dead chain there.
