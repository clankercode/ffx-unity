ready ee1811189f2c8b278096c48178b20ccab6c2b9ba

# mp-plugin-rally: `lib/rally.lua`

Who walks into a shared battle later, when they come, and their rallying cry. All of it is plain Lua, tested between made-up
games. **No real battle has run it**, nothing calls it yet, and FFXU still refuses battles with latecomers. `mod.toml` is
untouched.

| Item | Commit | Failed before the code |
| --- | --- | --- |
| 1. who can play it, the plan, its bytes | b290c3b63 | 76 of 76; one distance case more came with the code |
| 2. walk-ins and rescue | e44ef2fdc | 14 of 14, then 2 of 2 for a changed seat rule |
| 3. Call, caller byte, Cheer | 90c0a1a36 | 24 of 24; then a flood took 5,111 steps, now fixed; one flood case more came with the fix |
| 4. whole rooms, two gaps | d5a7b3089 (tests only) | no red run: these passed at once; planted faults show that they catch something |

## R1 polish, ee1811189
Six of the seven minor findings of `REVIEW-R1.md`. 23 of the new or changed cases failed on the old code.

| Finding | Now |
| --- | --- |
| 1. copied text | "we do not know yet what Mira's game can do". The desktop also has a "Waiting for ...'s game" text, so not that either |
| 2. distance | x and z only. Loading (16) and no player (32) count as another room: turn 4, near or far |
| 3. Switch before a rescue | said at `on_switched_in`, `on_aeon`, `rescue`, `go_alone`, and below. The library cannot notice a Switch nobody reports |
| 4. long bodies | the length is checked before the look-up. A test counts look-ups: none for a wrong length, up to the relay's longest body |
| 5. order | `late` goes by turn, then slot. The latecomers join `plan.reserve` in that order too |
| 7. test gaps | `reset()` keeping `alone`, and `carried()` emptying the queue, are each caught by a new test |

Finding 6 is left as it was: a cry whose command is never played is lost, as the design document has it.

## Checks, at ee1811189
| Command | Result |
| --- | --- |
| `unity.sh test EditMode`, the brief's filter | exit 0. 387: 383 passed, 0 failed, 4 skipped (they need a relay or its vectors). `MultiplayerRallyTests` 133 of 133 |
| `check-test-filter.py`, the brief's filter and base | exit 0 |
| `unity.sh check` | exit 0, compile ok |
| `check-privacy.py` | clean, exit 0 |
| planted faults (`mutate.py`) | 70 run, 0 missed |
| the plan's bytes against `lane/mp-battle-api`'s built codec (`cross/`) | not run again: the layout is the same, and that run had latecomers in any order. 105,807 random plans read the same. It also takes 87,553 blocks that we refuse |

**Steps:** 100 hostile Calls in a frame take 3,835 to 4,695, the test's own loop included (limit 5,000). Decoding the relay's
frames comes on top and is not in this figure.

## Where this differs from the brief
- **Turn by distance:** `1 + floor((d - 300) / 450)`, at most 6, from the design document's wording. The brief's `ceil` differs
  only at exact multiples: at 750 units it gives 1, this gives 2.
- **A player who leaves does not end the veto.** Games hear of it at different turns, so calling a walk-in off would split
  them. The characters come anyway, for whoever has the seat.
- **`rescue()` is new.** When the party has fallen no menu opens, so waiting for a turn would never end. If
  `should_veto_wipe()` is true, call `rescue()` in the same battle step: everybody comes, and the veto ends.
- **Also added from the design:** `caught` (the player a fiend touched starts at once), no walk-ins while an aeon is out,
  early Switches, `go_alone()`.
- **The cry:** once a battle for each player, no cooldown.

## Not certain
- If the whole line is late, the nearest one starts, on a tie the lowest slot. Logs show only the tie.
- Logged desktop plans fit the turns at about 450, 950, 1475 and 1600 units. One at about 1060 says turn 4, not 2; that guest
  was reloading, which now gives turn 4 here too.
- I found no recorded Start with a Rally block. The Call and the caller byte do match recorded ones.
- That a Switch really opens a second menu in the same turn. If it does, that menu counts (see below).
- Older desktop games that claim only the cry's bit count as unable here, as the brief has it. The desktop counts them as able.

## For Stage 1 `mp-rally`
- Change the front line and reserve before the battle loads (`plan.line`, `plan.reserve`).
- Allow the Rally flag (64), rule 4 and latecomers in `SharedBattle.cs`; give Lua the plan from `read_start`.
- In the game's own step: `bring_in(slot, chr)`, the end-of-battle veto, the party's Cheer and state.
- Tell Lua of an aeon that comes or goes, and of a Switch.
- Put the lineup right after the battle. **Nothing here does that.**

## For `mp-plugin-integrate`
- `pose.lua` sends 0 for both capability bytes. Claim caps2 `0x08` and caps `0x08` only once the walk-ins work.
- Poses have no `fresh` yet: set it on those given to `rally.plan`, or everybody counts as far (turn 4). Leave their `state`
  in: loading (16) and no player (32) count as another room.
- **Ask for Co-op before `rally.allowed`.** It does not look at the room's mode, and `rally` is on by default in all of them.
- Set the Rally flag only when `rally.allowed` and `#plan.late > 0`; rule 4 only when `rally.call_allowed` too.
- **Check the plan from `read_start` before `arrivals:begin`**, which trusts it. `StartCodec` lets through some that
  `decode_plan` refuses (turn 0 or 255, a character not in the line). Give its front and late lists to `rally.encode_plan`
  as `{ front, late }`, each latecomer `{ slot, chr, arrive }`: nil and why means refuse the Start.
- `arrivals:begin`, then `calls:begin`, with the Start's plan and seats.
- **Report every Switch with `on_switched_in(chr)` as it happens, and always before `should_veto_wipe`, `rescue`, `on_aeon`
  and `go_alone`**, not only at the next menu. The party can fall before that menu, and the rescue would then bring the same
  character a second time.
- At each party menu, in this order: `on_switched_in`, `on_turn(n)`, then `calls:apply(caller)` right before the command is
  played. `n` starts at 1 and goes up at **every** menu the party gets (actors 0 to 0x11), the one after a Switch included;
  it is not the battle's turn number.
- Our commands: `calls:carry(actor)` and `rally.add_caller`. Others': `rally.take_caller`, then `calls:carried`.
- At a `Seat`: `arrivals:on_seat`. When a player leaves the room: `calls:on_left`. At the end: `reset()` on both.
- Co-op's `battle_proto.lua` and `battle.lua` drop kind 14 and 87-byte commands: let both through.
- Not here: banner, toasts, the key for the cry, and the reasons beside the room's settings (`allowed` returns them).

Left in `.scratch/mp-plugin-rally/`: logs, `harness/` (quick runs outside Unity), `cross/`, `mutate.py`, `verify.sh`.
