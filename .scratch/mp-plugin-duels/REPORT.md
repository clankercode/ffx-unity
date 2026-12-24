ready 61ed9948e

# mp-plugin-duels: channel 9, duel records, and the way from a challenge to the Start

`lib/duels.lua` and its tests. **Nothing loads it yet.** Not run in a player, against a relay or against the desktop mod.

## Fix round 1: all nine findings

1. Before the Go a Dropped 8 ends the duel, after it it is void; 11 counts only after it. The accepter proposes `deps.drop(8, 6)`
   and closes on its echo, unless a Go was ordered first.
2. Review 1's frame: 11,298 steps before, **6,953** now. Dear work waits for a light frame. Also fixed: echoes of our own
   noes could push our own pick out of a frame.
3. Parity is required of both games, and of a Start that comes.
4. Our records must be in pick order; theirs may come in any.
5. The challenger waits 22 s, the player asked 20 s.
6. A team without a weapon, or with a slot over 199, reads (a vector has one) but ends the duel with Decline 6. The battle layer's
   own checks are listed above `duels.new`.
7. Tests for all 13 gaps; each of those mutants is now caught.
8. This report. Records' `u32` length was confirmed by review 1: closed.
9. Both comments reworded.

## Checks, at 61ed9948e

| Check | Result |
|---|---|
| `tools/unity.sh check` | "FFXU compile ok", exit 0 |
| `tools/unity.sh test EditMode`, the brief's filter, with vectors | exit 0; 504: 500 passed, 0 failed, 4 skipped (no relay binary or vectors) |
| of those, `MultiplayerDuelsTests` | 250 passed, 0 skipped |
| `check-test-filter.py`, `check-privacy.py` | ok, clean |

Red first, outside Unity: finding 1, 9 failed; finding 2, 11; findings 3 to 6, 18; the echoes, 6.

**Steps** (limit 10,000): the dearest frame of 100 messages found is 9,657: a search, not a proof.
Nine forged echoes of our own picks make 11,985; an honest relay sends none.

## Known

- Who leaves between a Go and its echo sees no winner; the other game sees a win. Review 1 saw it too; not changed.
- An opponent who floods every frame holds up their own duel until its time is up.

## For the battle layer

- `deps.drop(reason, of)` takes two numbers. Relay our own Dropped back to `on_dropped`.
- Give `tick` its own frame handler, and keep `main.lua`'s 64 messages a frame.

Left in `.scratch/mp-plugin-duels/`: logs, `harness/`, `mutate.py`, and `f1/` (this round's logs and mutants).
