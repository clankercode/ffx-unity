# `ffx-rust-battle-hook-routes.patch`: hooks fire on four battle functions and on every script native

**Status:** carried (lane B598 mp-native-routes, 2026-12-23). It applies to the pinned `upstream/ffx-rust` revision
`0bdfabe`, after every other carried patch. No other patch touches the same lines, so its place in
`carried-patches.txt` does not matter; it is last because it is the newest.

## Why it is carried

`Table::chain` hooks a call that goes through `ffx-host`'s function table. Six functions the multiplayer battle sync
has to hook were called as plain Rust by their only (or main) caller, so a hook on them never fired:

| Function | Address | Direct call (pinned revision) | What a hook is for |
| --- | --- | --- | --- |
| `MsRegistInputCue` | `0x007b2430` | `ffx-battle/src/process.rs:647` | see or refuse the turn that was accepted |
| `MsCheckAutoInput` | `0x00792120` | `ffx-battle/src/input.rs:1017` | give a fiend's turn to a player's menu |
| `MsEffectLimitStart` | `0x007afd30` | `ffx-battle/src/effect.rs:453` | an overdrive's window opens |
| `MsEffectLimitSync` | `0x007afde0` | `ffx-battle/src/effect.rs:661` | hold or release that window |
| `Native_Random` | `0x00857400` | `native::find` (`native.rs:879`) | a private random stream for AI scripts |
| `Native_Random16` | `0x00857680` | `native::find` (`native_move.rs:5382`) | the same |

[ffx-rust-hook-table-bypass.md](ffx-rust-hook-table-bypass.md) has the mechanism and the other places it occurs.

## What it changes

- **The four battle calls** (`ffx-battle`: `process.rs`, `input.rs`, `effect.rs`) go through the `call` their caller
  already has, by address, as the calls beside them do (`TOSetBtlActiveChr`, the overdrive windows). With no hook the
  table's entry is the same Rust function with the same words.
- **The script natives** (`ffx-script/src/vm/bridge/run.rs`): `call_int` and the float path of `script_finish_native`
  ask the host whether a hook sits on the native's address (`NativeHost::hooked`, false by default) and only then call
  the address instead of the Rust version `native::find` gives. This covers all natives, not only the two randoms: the
  same miss cost lanes B254 and B255 a hook each.
- **The question's way to the table:** `ffx_bridge::route::hooked` and `Router::hooked` (false by default),
  `Exec`'s answer, and `Table::is_chained`, a small set beside the chains that `chain`, `register` and `wrap` keep.

## What does not change

- With no hook on an address, the same Rust function runs with the same arguments. The unhooked natives keep their
  short cut, at the price of one lookup in a set of the hooked addresses.
- No hook FFXU has today starts to fire because of this patch: none of them sits on a native that has a Rust version
  (checked against all 1514 in lane B598).
- A native reached by a direct Rust call from another port (not from a script) still skips its hook. The
  multiplayer hooks do not depend on such a call.

## What a hook gets

- `args.stack` holds the function's own words first, then zeros: the callers pad their calls.
- A script native gets `(worker, args, stack)`. A hook that answers without going on must take the native's
  arguments off the script stack itself: `Native_Random` takes one, `Native_Random16` none.

## Tests

`native/ffx-unity-core/src/battle_routes.rs` drives each game caller on a bare executor (no game files) with no hook,
with a hook that counts and goes on, and with one that answers for the function.

Run against the patch before this one, six of the seven tests fail; the seventh only checks that the ports exist.

**Behaviour (lane B598).** `tools/native.sh test linux --test fast_paths_battle_ab -- --nocapture` prints the same 38
battle events, byte for byte, before the patch, after it, and with a counting hook on all six (`FFXU_HOOK_CENSUS=1`).

**Live census.** `--hook-census` puts a counting hook on each of the six (`battle_routes::register`); a normal run has
none. Counts from hidden players on local-box, developer saves:

| Function | Overdrive battle, save 7 | Same battle, save 82 | Blitzball tutorial, save 24 |
| --- | --- | --- | --- |
| `MsRegistInputCue` | 1 | 2 | 0 |
| `MsCheckAutoInput` | 1 | 2 | 0 |
| `MsEffectLimitStart` | 1 | 1 | 0 |
| `MsEffectLimitSync` | 49 | 49 | 0 |
| `Native_Random` | 0 | 0 | 73 |
| `Native_Random16` | 13 | 21 | 0 |

The battle runs are `--selftest-overdrive=tidus --devsave=N --hook-census`; both passed. The blitzball run is
`--selftest-blitz --devsave=24 --blitz-speed=8 --blitz-warp=62,0 --blitz-seconds=60 --hook-census`; the self-test
itself failed, because without `--blitz-drill=0` it waits at the passing drill. Only its counts are used here.

Neither battle shows `Native_Random`: a scan of the shipped scripts finds it (native `0x00a6`) in 90 event script
files, most of all blitzball's, and in no monster script. `Native_Random16` is the one that fired in both battles.

## Upstream PR text

> **Hooks: route four battle calls through the host, and let a chain on a script native fire**
>
> `Table::chain` misses callers that run a port as a plain Rust call. This routes `MsRegistInputCue`,
> `MsCheckAutoInput`, `MsEffectLimitStart` and `MsEffectLimitSync` through the `call` their callers already hold, and
> makes the script interpreter call a native by address when a chain sits on it (`NativeHost::hooked`,
> `Router::hooked`, `Table::is_chained`). Unhooked natives keep the direct call. Both new trait methods default to
> `false`, so other hosts need no change. Behaviour without hooks is the same.

## Dropping it

Once upstream has an equivalent, remove the patch's line from `docs/upstream/carried-patches.txt` and run
`tools/native.sh clippy`, `tools/native.sh test linux` and `tools/native.sh build linux`. The tests in
`battle_routes.rs` fail if one of the six stops being routed.
