ready 30e42f8da

# B598 mp-native-routes

`Table::chain` now fires on the six functions. With nothing chained, the battle A/B is unchanged.

## What was exposed

- Carried patch `docs/upstream/ffx-rust-battle-hook-routes.patch` (write-up beside it, last line of `carried-patches.txt`).
- `MsRegistInputCue` 0x007b2430, `MsCheckAutoInput` 0x00792120, `MsEffectLimitStart` 0x007afd30 and `MsEffectLimitSync`
  0x007afde0 go through the `call` their caller already holds.
- `Native_Random` 0x00857400 and `Native_Random16` 0x00857680: the script interpreter calls a native by address when a
  chain sits on it. **This covers every script native, wider than the brief's two.** No FFXU hook sits on a native with a
  Rust version, so none starts to fire.
- `native/ffx-unity-core/src/battle_routes.rs`: addresses, census links (chained only with `--hook-census`), 7 tests.
- No new plug-in export (352, same list as build 288). No Lua API change.

For the lanes that chain these: `args.stack` is the function's own words, then zeros. A link on a script native that does
not go on must take the native's arguments off the script stack itself (`Native_Random` one, `Native_Random16` none).

## Commits

- ec000d05c patch, write-up, list line
- 791873ca8 chain tests
- 08e45f64c A/B and census results
- 30e42f8da `ffx-rust-hook-table-bypass.md` updated

## Tests

| Check | Result |
| --- | --- |
| `tools/native.sh test`, before | 1178 passed, 0 failed, 4 ignored |
| `tools/native.sh test`, final | 1185 passed, 0 failed, 4 ignored |
| `build linux`, `install-unity linux`, `clippy`, `tools/unity.sh check` | exit 0 |
| New tests against the old patched copy | 6 of 7 fail, as they should; the 7th only checks the ports exist |
| Battle A/B (`fast_paths_battle_ab`) | the same 38 events before, after, and with a counting link on all six |

Live census, hidden players on x-boss (build 288's player with this plug-in):

| Function | Overdrive, save 7 | Overdrive, save 82 | Blitzball, save 24 |
| --- | --- | --- | --- |
| MsRegistInputCue | 1 | 2 | 0 |
| MsCheckAutoInput | 1 | 2 | 0 |
| MsEffectLimitStart | 1 | 1 | 0 |
| MsEffectLimitSync | 49 | 49 | 0 |
| Native_Random | 0 | 0 | 73 |
| Native_Random16 | 13 | 21 | 0 |

- All six fire live, but not in one battle: `Native_Random` is in 90 event script files and in no monster script. A
  private random stream for monster scripts therefore needs `Native_Random16`, not `Native_Random`.
- Both overdrive self-tests passed. **The blitzball self-test exited 1**: I left out `--blitz-drill=0`, so it stopped at the
  tutorial's passing drill. Only its counts are used, and it was not rerun.

## Not done or not verified

- Windows plug-in build: not run.
- EditMode tests: not run (no C# changed; only the compile check).
- The cost of the extra set lookup per script native was not timed.
- A native reached by a direct Rust call from another port still skips its hook (listed in the bypass document).
- Nothing was sent upstream; the pull request text is in the patch's write-up.
