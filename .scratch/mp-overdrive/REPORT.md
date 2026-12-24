# mp-overdrive: shared-battle Overdrive mini-games (mod API 64)

The owner plays; every other game holds the Overdrive until the owner's result is injected. Off by default.

| Item | Commit | Failed first |
| --- | --- | --- |
| 1. native hold, inject, fail-safe | 5927aa2ae | 15 of 17 tests |
| 2. C ABI (9 exports), live test | ae938b0a2 | no red run |
| 3. codecs, interop | 8bda532c7 | 24 of 26, with item 4 |
| 4. `ffxu.overdrive_sync`, docs | 16ee4dbec | as item 3 |

## Checks
| Command | Result |
| --- | --- |
| `native.sh clippy` | exit 0 |
| `native.sh test linux --lib -- overdrive_sync` | 17 passed |
| `native.sh test linux --test overdrive_sync` | 6 passed |
| same, Fury only | passed 4 of 4 runs |
| `native.sh test linux --test battle_sync_live` (sync off) | 4 passed; 12 turn hashes equal mp-battle-tap's |
| `native.sh` Linux build and install, Windows build | exit 0; same 372 exports |
| `unity.sh check` | compile ok |
| `check-test-filter.py "OverdriveSyncTests"` | ok |
| `unity.sh test EditMode` (the brief's filter) | 73 passed |
| `check-privacy.py` | clean |

The `unity` CLI hung after the 73 results; killed by PID.

**Live:** for Swordplay, Bushido, Fury and Slots, the owner's, sync-off and watcher's battles have equal turn hashes and HP;
a miss gives another battle. It goes on after a timeout, disarm, silence, seat change or all-zero result.

## Merge with B611
- `OverdriveRefusal(m)` is the only gate: its body becomes `SharedBattleRefusal(m)`.
- `bs.overdrive_result` calls `OverdriveApply(m, body)`; events come from `OverdriveEventTable(m, e)`.
- Conflicts, keep both sides: `ffx_unity_core.h` (four lanes), `docs/modding.md` (`mp-encounters`).
- Battle numbers are not the battle tap's.
- The mod must check that the sender commands the character.

## Known limits
- A local miss has `y` = the time limit; the desktop's has 0, 0. One side must decide.
- After a local miss the battles may differ.
- Fury played until time runs out gave 5 or 6 hits, sync on or off. Cause unknown; the test stops at 4.

## Not run
`--hook-census`, underwater reels, Wakka's other reels, a seat change during held reels, the real clock, an IL2CPP player, a
mod in a running player, the desktop mod.

Left in `.scratch/mp-overdrive/`: logs, two scripts.
