ready 01319da7780ed4abc9ec84569a7fb842be4d850c

# mp-overdrive: shared-battle Overdrive mini-games (mod API 64)

The owner plays; every other game holds the Overdrive until the owner's result is injected. Off by default.

## Fix round 1

- **M1:** native and C# read the 12 symbols as four spins of three: each all 0 to 10 or all 0xFF, at least one run. A result
  without the spin of the reels up here is refused and they stay held; an early one is dropped as they open.
- **m1:** a result queued before its window counts even if the seat has moved here.
- **m2:** `docs/modding.md` covers the `(0, 0)` miss, which misses are sent, and long timeouts.
- **m3:** merge notes below.

| Test | Before | After |
| --- | --- | --- |
| native unit | 4 of 20 failed | 20 passed |
| live Attack Reels | failed: real result refused (-1) | passed: owner's and watcher's turn hashes and HP equal |
| `OverdriveSyncTests` | 3 of 28 failed | 28 passed |

## Checks

| Command | Result |
| --- | --- |
| `native.sh clippy` | exit 0 |
| `native.sh test linux --lib -- overdrive_sync` | 20 passed |
| `native.sh test linux --test overdrive_sync` | 7 passed |
| `native.sh test linux --test battle_sync_live` | 4 passed |
| Linux build and install, Windows build | exit 0; same 372 exports |
| `unity.sh check` | compile ok |
| `check-test-filter.py "OverdriveSyncTests"` | ok |
| `unity.sh test EditMode` (the brief's filter) | 684 passed, 1 skipped (needs the game folder) |
| `check-privacy.py` | clean |

## Merge notes

- **Gate:** B611 has `BattleRefusal(m)`, `mp-encounters` has `SharedBattleRefusal(m)`. Make one the shared gate and have
  `OverdriveRefusal(m)` call it.
- **B611:** add `bs.overdrive_result`, calling `OverdriveApply(m, body)`; `bs.supported().overdrives` is fixed to false.
- **Conflicts, keep both sides:** `ffxu-dev` (at f47c7f904) in `game.rs` (`reset()`) and `docs/modding.md` (checks list);
  `ffx_unity_core.h` with B611 and `mp-encounters`; `docs/modding.md` with `mp-encounters`.
- Battle numbers are not the battle tap's. The mod must check that the sender commands the character.

## Known limits

- The review says the desktop mod has the old symbol rule: mixed rooms need the change there too.
- Timeout and release misses are not sent, so battles may then differ.
- Fury played to the end gave 5 or 6 hits, sync on or off. Cause unknown; the test stops at 4.

## Not run

Live: Status and Aurochs Reels, an early result with a moved seat, underwater reels. Also `--hook-census`, an IL2CPP player,
a mod in a running player, the desktop mod, the merged trees.

Left in `.scratch/mp-overdrive/`: logs and scripts; this round's in `fix1/`.
