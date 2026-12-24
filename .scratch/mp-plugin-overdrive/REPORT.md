ready 55ab404c0915b71567c75816bfaa92fd2afac868

# mp-plugin-overdrive: `lib/overdrive.lua`

Only a character's player plays their Overdrive; every other game goes on with that result. Tested between made-up games.
**No real game has run it**, and nothing calls it yet. `mod.toml` is untouched.

| Item | Commit | Failed first |
| --- | --- | --- |
| 1. Limit and Reel | 6db0fff74 | 19 of 19 |
| 2. controller, whose word counts | a1653828a | 43 written before it; 7 more came with it or after |
| 3. rooms, handover, floods | ffcd3226b | floods 9 of 9, two ordering faults; the room tests had no red run |
| 4. last results of a battle that ends | 55ab404c0 | 1 of 1 |

## Checks, at 55ab404c0
| Command | Result |
| --- | --- |
| `unity.sh test EditMode`, the brief's filter and `MultiplayerPresence` | 350: 346 passed, 0 failed, 4 skipped (they need a relay or its vectors); `MultiplayerOverdriveTests` 96 of 96 |
| `check-test-filter.py`, the brief's filter | **exit 1**: it leaves out `MultiplayerPresenceTests`, which came with the parent branch |
| the same with `MultiplayerPresence` | exit 0 |
| `unity.sh check` | exit 0, compile ok |
| `check-privacy.py` | clean, exit 0 |
| 26 planted faults (`mutate.py`) | all caught |
| the tests over `lane/mp-overdrive`'s built API 64, outside Unity (`real64/run.sh`) | 96 passed |

The reference docs have no Limit or Reel vectors; the tests spell the bytes out.

**Steps:** 200 hostile messages in a frame: 9,975 at worst, just under 10,000 (the test's own loop is 4,423). With 16 events of
our own as well: 15,121; a mod is never stopped under 20,000.

## For `mp-plugin-integrate`
- `api = 64`. `Overdrive.new{ send =, log =, say =, changed = }`.
- **Host: `standby(true)` once its battles would be shared.** API 64 shares only battles that begin while armed, and a host's
  begins before it has a number.
- `on_battle_start(id, me, seats, take_turns, host)`: guest before `apply_start`, host at `starting`.
- `on_seats_changed(seats, host)`: at each `Seat` and new host.
- `on_turn(id)`: not in the brief; Take turns needs it at each party menu point.
- `on_wire(from, payload)`: in the same row as `Seat`, or games judge differently. `room:listen` must admit 22 and 302 bytes.
- `tick()` each frame after the messages; `on_battle_end()`; `reset()` out of the room.
- HUD: `waiting_for_overdrive`, `off`.
- A member whose game lacks API 64 plays its own mini-games, and the battles split. Nothing here checks for that.

## Known limits
- Reels follow the lead's new rule (each spin whole or not at all, one ran). `lane/mp-overdrive` has it only
  uncommitted: at dd9c67b9d FFXU still refuses Attack, Status and Aurochs Reels.
- The host's word counts for any character, as the brief has it, even while its player is there.
- A timeout is each game's own miss and is not sent.
- After 8 malformed results a player is not heard in that battle.

Left in `.scratch/mp-plugin-overdrive/`: logs, `harness/`, `real64/`, `mutate.py`, `verify.sh`.
