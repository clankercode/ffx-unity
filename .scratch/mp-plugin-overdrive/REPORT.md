ready f6888935d3ecf94bd0a9ad37c2d872e123ab8ae3

# mp-plugin-overdrive: `lib/overdrive.lua`, fix round 1

Review 1's six findings are fixed. **No real game has run it**; nothing calls it yet. `mod.toml` is untouched.

| # | Fix | Tests red before |
| --- | --- | --- |
| 1, 6 | actors worked out once a tick; 8 events a tick, not 16, when others' results came | 3 |
| 2 | the eighth malformed result mutes, not the first | 1 |
| 3 | a refused result takes no place; early reels are kept by their spins | 11 |
| 4 | a host let go of asks again after 1, 2, 4 ... 256 ticks; a battle that began unheld answers `false` and sets `off` | 7 |
| 5 | results lost to the cap are logged once a player and battle; they are still lost | 1 |

**Flood**, Take turns, 6 senders, 60 runs at the game's 2 ms (before: run outside Unity):

| Messages | Before | Now | Bar |
| --- | --- | --- | --- |
| 24 | 26,371 steps, 28 stopped | 8,334, 0 stopped | 10,000 |
| 200 | 32,179 steps, 53 stopped | 14,430, 0 stopped | 18,000 |

With 32 events of our own as well: 17,840. Older floods: 9,976 at worst.

## Checks, at f6888935d
| Command | Result |
| --- | --- |
| `unity.sh check` | `FFXU compile ok`, exit 0 |
| `check-test-filter.py --base 8367fbdb4` | exit 0 |
| `unity.sh test EditMode`, the brief's filter | 374: 370 passed, 0 failed, 4 skipped (need a relay or its vectors); `MultiplayerOverdriveTests` 120 of 120 |
| `check-privacy.py` | clean, exit 0 |
| planted faults (`mutate.py`) | 45 of 47 caught; the other 2 remove a doubled guard |

Outside Unity:
- The tests over mp-overdrive's built API 64: 120 passed.
- 600 random rooms: no split, none stuck. With false reels: no split, 3 stuck, each by a sender past its own cap.

## For `mp-plugin-integrate`
- **Host: `standby(true)` before its battles.** Without it `on_battle_start` now answers `false`. `standby` may answer
  `false, why`; `tick()` goes on asking.
- It now calls `overdrive_sync.status` too.
- `on_battle_end()` with 32 events waiting: up to 15,017 steps.
- Other wiring: this file at b093dcb6c.

## For M4: differences from the desktop mod (found by review 1)
- The host's result counts for a seat somebody holds. The desktop takes it only for an empty seat or the host's own.
- Under Take turns anyone of the round may give the first result. The desktop also checks whose mini-game it is.

## Known limits
- Within 256 ticks of a new hold, a host's battle may be called not shared if the mod hears of it before FFXU counts it.
- Finding 3 rests on mp-overdrive's uncommitted refusal of other reels.

Left in `.scratch/mp-plugin-overdrive/`: logs (`fix1-*`, `v-*`), `harness/`, `real64/`, `mutate.py`, `verify.sh`.
