# `ffx-rust-duel-hook-routes.patch`: hooks fire on the four battle functions a duel answers by team

**Status:** carried (lane mp-duel-six-actor-spike, 2027-01-01). It applies to the pinned `upstream/ffx-rust` revision
`0bdfabe`, after every other carried patch. It needs `ffx-rust-battle-hook-routes.patch` before it, which adds
`ffx_bridge::route::hooked`.

## Why it is carried

In a duel six party members fight, three a side ([multiplayer-duel-engine.md](../multiplayer-duel-engine.md)). The
game takes all six for friends, so four of its functions need another answer. `ffx-rust` calls them as plain Rust,
where `Table::chain` does not see it:

| Function | Address | Direct calls in `ffx-battle` (pinned revision) | What a duel's hook does |
| --- | --- | --- | --- |
| `MsGetChrBit` | `0x00794330` | 13, in `ability`, `actor`, `after_damage`, `body`, `camera`, `minor`, `stat`, `stat_set` | "the monsters" and "the party" are the other team and the own one |
| `MsGetBattleEndStatus` | `0x007928d0` | 5, in `battle_end`, `damage_end`, `input` | the battle goes on until a team is out |
| `MsSetRamChr` | `0x0079b4f0` | 3, in `exchange`, `save_param` | team B's actors get their own team's shared commands |
| `MsCalcChrDirAll` | `0x00793cb0` | 1, in `read` | everyone faces the other team |

## What it changes

- **The first three** are called from places that hold no `call`. So the function itself asks
  `ffx_bridge::route::hooked(address)` and, only with a hook there, calls the address with the original's words. The
  body is now `..._unhooked`, and that is what the address runs: a hook's `next.call` ends there and never comes back
  to the hook.
- **`MsCalcChrDirAll`** has one caller, which does hold a `call`: it goes by address, as the calls beside it do.
- The four addresses are public constants (`MS_GET_CHR_BIT` and so on).

## What does not change

- Without a hook the same Rust function runs with the same arguments, for the price of one lookup in the set of hooked
  addresses. FFXU's duel hooks are always registered, so in FFXU the calls do go through the table. Each hook then
  reads one atomic and goes on.
- Without a router on the thread (`hooked` is false then) the calls stay plain Rust.

**A caution for new code:** a hooked function works on the game's own memory, not on the `Mem` its Rust caller passed.
Code that runs `ffx-battle` on a copy (`battle::Overlay`) must not reach one of the first three. Today only
`battle_cameras::first_present_id` calls into them from `native/`, on the live memory.

## What it leaves out

`MsBtlGetPos` (`0x007abfe0`) has direct callers too. Their vectors are often the ports' own frames, which lie outside
the game's memory, so a hook could not write its answer there. The duel needs no hook on it: it gives the battle's own
copy of the position file six places.

## Tests

`native/ffx-unity-core/src/battle_routes.rs`: `chr_bit_fires_for_rust_callers_and_can_be_replaced`,
`battle_end_status_fires_and_decides_the_end`, `set_ram_chr_fires_for_each_actor_set_up` and
`calc_chr_dir_all_fires_in_the_load` drive a game caller of each on a bare executor (no game files). `--hook-census`
counts all ten routed functions in a run.

## Upstream PR text

> **Hooks: let a chain on four battle functions see their Rust callers**
>
> `MsGetChrBit`, `MsGetBattleEndStatus` and `MsSetRamChr` are called as plain Rust, so `Table::chain` misses those
> calls. Each now calls its address when `route::hooked` says a chain sits on it; the body moves to `..._unhooked`,
> which the port runs. `MsBtlReadManage` calls `MsCalcChrDirAll` by address. Behaviour without hooks is the same.

## Dropping it

Once upstream has an equivalent, remove the patch's line from `docs/upstream/carried-patches.txt` and run
`tools/native.sh clippy`, `tools/native.sh test linux` and `tools/native.sh build linux`. The four tests above fail if
one of the functions stops being routed.
