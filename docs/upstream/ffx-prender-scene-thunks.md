# Missing `g_PhyreScene` thunks `0x00638f50` / `0x00638f80` stop the Farplane entrance

Observed with pinned ffx-rust (`upstream/ffx-rust`), embedded in FFXU without Unicorn. Reproducer: entering the Farplane (`ikai01`, map 257, story 1132, walking forward from Guadosalam / Farplane Road).

**What happens.**

- `YnMapChain_clearBit0_0091a200` and `YnMapChain_setBit0_0091a220` (Atel natives `0x802d` / `0x802c`) are ported in `ffx_prender::m5m_b::chain_bit0`. After clearing or setting bit 0 of the map chain object, they call `0x00638f50` (`SCENE_CALL_CLEAR`) or `0x00638f80` (`SCENE_CALL_SET`).
- In `FFX.exe`, both addresses are 11-byte `mov ecx, [g_PhyreScene]; jmp <method>` thunks (`8b 0d d8 b9 cc 00 e9 ...`) to:
  - `0x0065f0e0` (`PhyreScene_resetMapObjects_0065f0e0`), ported in `ffx-hook/src/ported/m5_render.rs`
  - `0x0066f380` (`PhyreScene_linkMapObjects_0066f380`), ported in `ffx-hook/src/ported/m5_render.rs`
- `ffx_host::exec::Shared::resolve_call` follows plain `jmp rel32` (`e9`) and `jmp [iat]` (`ff 25`) thunks, and `ffx_host::leaf::decode` handles one-instruction leaves, but neither handles `mov ecx, [global]; jmp <method>`. Because the two thunks have no `ported!` / `host_only!` entry, `ffx-host` stops the game thread at `unported address 0x00638f50 (not in ffx.sym)` on the first call.

**Suggested upstream fix (either one suffices):**

1. Register `0x00638f50` and `0x00638f80` in `ffx-hook/src/ported/` (e.g. `m5_render.rs` or `glue.rs`) using `ffx_prender::glue::bridge::on_global(h, SCENE, ...)` (the same pattern used by the other `graphic*` scene forwarders in `glue.rs`), or call `0x0065f0e0` / `0x0066f380` directly via `on_global` from `m5m_b::chain_bit0`.
2. Optionally, add a static check in `ffx-host` tests walking all call targets in the ported crates against `ffx_host::ports::table()` + `resolve_call` + `leaf::decode` so future missed thunks are caught at test time.

**What FFXU does instead** (`native/ffx-unity-core/src/scene_thunks.rs`, no upstream edit):

- Registers `0x00638f50` and `0x00638f80` in FFXU's `Table` as `Conv::Cdecl`, 0-word `Port::Exec` entries that read `[0x00cc_b9d8]` (`g_PhyreScene`) and call `0x0065f0e0` / `0x0066f380` (`Conv::Thiscall`, 0 stack words), returning `0` if `g_PhyreScene` is null.
- Adds a native census test (`scene_thunks::tests::census_ported_call_targets_against_table`) that walks every call target across all 25 ported crates in `upstream/ffx-rust` against the built table and asserts zero unregistered `mov ecx, [global]; jmp` thunks remain.
