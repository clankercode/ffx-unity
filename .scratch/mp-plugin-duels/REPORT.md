ready c7a650289

# mp-plugin-duels: channel 9, duel records, and the way from a challenge to the Start

`lib/duels.lua` and its tests. **Nothing loads it yet.** Not run in a player, against a relay or the desktop mod.

## Fix round 2: review 2's four findings

1. **N1.** The opponent's noes to other players no longer count as their messages in our duel. A pick behind 60 of them
   arrives. Up to 16 a frame leave the work on the records alone; more put it off. Simulated against a desktop opponent, all
   duels reach the preview (six cases, 120 to 290 challenges a second).
2. **N2.** Code unchanged; now in the contract above `duels.new` and under "Known".
3. **N3.** The list has owned gear, names, shared commands, bag and hidden pieces; `start()` names the changed save.
4. **N4.** Step counts corrected, below.

Red first: 22 of the 43 new tests fail on the old code. All 14 mutants are caught, four only by tests added afterwards.

## Steps (limit 10,000)

| Frame | Dearest found |
|---|---|
| 64 messages, what `main.lua` takes | **9,007** |
| 100 messages | **11,413**, over |
| 98 noes to others and the hollow stream | 6,858 |

Searches, not proofs, with an honest relay.

## Checks, at c7a650289

| Check | Result |
|---|---|
| `tools/unity.sh check` | "FFXU compile ok", exit 0 |
| `tools/unity.sh test EditMode`, the brief's filter | exit 0; 547: 543 passed, 0 failed, 4 skipped (no relay binary or vectors) |
| of those, `MultiplayerDuelsTests` | 293 passed, 0 skipped |
| `check-test-filter.py`, `check-privacy.py` | ok, clean |

## Known

- The challenger's 120 s load limit can cross its own Go: it has called off, the other game has won.
- Who leaves between a Go and its echo sees no winner; the other sees a win.
- An opponent who floods every frame holds up their own duel until it times out. So do over 16 noes in every frame: at the
  relay's 300 a second, only below 19 fps.

## For the battle layer

- Send no Go within a round trip of the 120 s.
- Keep `main.lua`'s 64 messages a frame: the budget depends on it. Give `tick` its own frame handler.
- `deps.drop(reason, of)` takes two numbers. Relay our own Dropped back to `on_dropped`.

Left in `.scratch/mp-plugin-duels/`: logs, `harness/`, `f1/`, `f2/`.
