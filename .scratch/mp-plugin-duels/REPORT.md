ready d95fa1e07

# mp-plugin-duels: channel 9, duel records, and the way from a challenge to the Start

`lib/duels.lua` and its tests. **Nothing loads it yet**, and `main.lua`, `mod.toml` and `room.lua` are untouched: FFXU still drops
channel 9 and claims neither `0x40` nor `0x80` (a test runs the bundled mod to hold that). Nothing was run in a player, against a relay
or against the desktop mod: the game's calls in the tests are made up.

| Commit | Item |
|---|---|
| 3fc3d0604 | 1. Channel 9 messages |
| 3dc6f9a19 | 2. Team (version 2) and opponent block |
| d9fcef911 | 3. Challenge, consent, draft, records, Ready, Start |
| d95fa1e07 | 4. Tests for what mutants got past |

## Wire: where the brief and the sources differ

- **Accept** is `id u32, starter u8, recipe u16`, not mode/flags (`pvp-vectors.json`).
- **Pick** also allows `chr 0xFF`, a pass (design 3.18). Other values over 6 are refused.
- **Records** has a `u32` length before the stream. `design.md` does not say so and no vector holds a Records message; it comes from
  `mod.md` 1.1 (`bytes`) and a desktop/browser comparison note. The local recordings leave its bytes out, so **check it against a real frame**.
- **Decline**: `decode` refuses a reason over 8, as briefed. In a duel such a message still counts as a plain no (design 3.18).
- Caps: 16 weapons and 16 pieces of armour a record, 3,211 bytes a team, 4,096 packed. They are in the vectors and the build notes,
  not in `design.md`.
- All 16 channel 9 vectors, 2 good and 14 bad blocks, 12 draft cases and 112 refused rules bytes agree.

## What the game must provide (`deps`, documented above `duels.new`)

- `duels_supported = true` only when the game has six party actors, three with another save's stats, sides reversed, no rewards, and
  the player's own save back afterwards.
- `team(chars, bracket)` must cut the stats to the bracket. That rule, the extra hash parts and all UI are **not in this lane**.
- `start(start)` enters stage `0x01A90005` and sends the Start with `start.block`. The Start's reader gives `takes_start` the block
  alone, without the two encounter bytes behind it.
- Relays of channel 9 go to `on_wire` in the relay's order, **our own echo included**. `room.lua` drops them and refuses to send them today.
- Call `heard(from)` for anything a player sends, and `on_go`, `on_dropped`, `on_left`, `leave` and `reset` as named.
- The Pose must claim parity `0x02` too, or nobody can challenge.
- Give `tick` its own frame handler: `main.lua`'s is near its limit.
- My own choices: the challenger gives up a Start after 30 s; the frame limits below. The battle layer has to keep the load
  barrier (12 s after the game's own load); here only the 120 s cap stands.

## Tests

| Check | Result |
|---|---|
| `tools/unity.sh check` | "FFXU compile ok", exit 0, at d95fa1e07 |
| `tools/unity.sh test EditMode`, the brief's filter, at d95fa1e07 | 434: 430 passed, 0 failed, 4 skipped (no relay binary or relay vectors) |
| of those, `MultiplayerDuelsTests` | 180 passed; 4 skip without `FFXU_TEST_PVP_VECTORS` |
| `check-test-filter.py`, the brief's command | exit 0 |
| `check-privacy.py` | clean |

The numbers are from the results file, complete at 03:19 (`editmode-results.keep.xml`). The `unity test` CLI then hung after its editor
had exited, and held a build slot for 17 minutes until I ended it by PID; so the script's own exit status says nothing. Noted for the
build lane in `build-waits/mp-plugin-duels.md`.

**Red, then green** (outside Unity, `item*-red.txt`): item 1 10 failed, then 10 passed; item 2 10 failed, then 21 passed; item 3 138
failed, then 176 passed. Most were red because the function did not exist, and I corrected some expectations and step limits while
implementing. So 71 small breaks of the code were run against the final tests as well: all were caught (`mutants-final.txt`).

**Steps** (limit 10,000): 120 hostile messages at most 8,942; a duel while 14 others flood 9,252 (the test allows 9,500); a whole duel
with the longest teams 3,900 in a frame; a deflate bomb 1,237. Each message past the limits still costs some 35 steps, so keep
`main.lua`'s 64 a frame.

## Sources

Besides the docs named in the brief I read build notes in `/data/ff33-wt/notes` (layout, timers), and one search printed matching lines
of `mp-main/tools/pvp-vectors/gen.py`, which is source, not docs. No code or comment was copied.

Left in `.scratch/mp-plugin-duels/`: the run logs, the results file, `mutate.py`, `t.sh` and `harness/` (runs the tests without the editor).
