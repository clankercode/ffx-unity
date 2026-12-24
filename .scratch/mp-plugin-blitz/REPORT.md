ready edff2773f3b4551996906528cbbb44c8a8d1495e

# mp-plugin-blitz: blitzball duels, channel 10

`lib/blitz.lua` has the wire codec and the match controller; `MultiplayerBlitzTests.cs` tests both. Nothing loads the library
yet: `main.lua`, `mod.toml` and every other file are untouched, and the bundled mod still drops channel 10 and advertises
neither 0x01 nor 0x02 (a test holds it to that).

**Not tested:** a real game, a real relay, a desktop player. The game side in the tests is a fake that runs ticks and holds.

## Commits

| Commit | What |
|---|---|
| 398a2d65e | the messages of channel 10, read and written |
| ff673b331 | from an invite to full time, two games in step |
| db39f8027 | floods, slow games and the work of a Start |
| edff2773f | tests for what small breaks got past |

## Where design.md 3.20 differs from the brief (design.md followed)

- **Confirm 11 is not an answer to a Decide.** It is each player's "Play" on the preview: an id, no tick. A Decide counts when the
  relay brings it back to everyone, its sender included.
- **A Decide has 1 to 4 choices**, not up to 32. An Aim has 1 to 30 shots.
- **Unknown Decline and End reasons are read, not refused.** design.md wants them shown as a plain "declined" or "ended"; refusing
  them would leave a match hanging.

## Wire checks

- Against the desktop mod's `blitz-vectors.json` (sha256 begins b44e2de1, as design.md pins it): 14 short messages read and are
  written byte for byte, both Start vectors read, all 22 bad messages are refused, and all 960 team B legality cases agree. A Start's
  head is written byte for byte; its packed block may differ, since any deflate of it is valid.
- The vectors stay outside the repository. Those tests run only with `FFXU_TEST_BLITZ_VECTORS=<file>` and skip without it.
- **Not covered here:** the vectors for the hash record, its masks and the variable table. That work belongs to the native side.

## What Stage 1 (VMT) must give

The full contract is the comment above `blitz.new`. In short:

- The game provides `hold_tick`, `release_tick`, `write_var`, `read_hash`, `make_start`, `load_start`, `levels`, `busy`, `caps2`,
  `clock_ms`, `send`, `on` and `blitz_supported` (must be exactly `true`).
- The game calls `on_seeded()`, `on_decision(d)` and `on_full_time(a, b)`.
- **A decision must hold by itself, natively, in the tick it comes up.** Lua hears of it later, so it cannot arm that hold in time.
- `release_tick()` must be harmless with no hold. If it returns false it is asked again each frame.
- The game puts the player's own save block back on "closed". This library never touches it.

## For mp-plugin-integrate

- `lib/room.lua` drops channel 10 (`room.DROPPED`) and `room:relay` refuses to send on it. Both must change.
- Call `on_wire` for each relay, our own included, in order; then `tick()` once a frame. Forward `on_left`, `leave` and `reset`.
- **Leave `blitz:due()` steps free in the frame.** Work on a Start takes more than 10,000 steps in a few frames (below).

## Choices of this lane, not in design.md

- **A Start whose block packs to over 10 KiB is refused**; the wire allows 32 KiB. 32 KiB of empty deflate blocks cost about 32,600
  steps. The longest Start-sized battle frame in the desktop captures was 8,999 bytes (lengths only were read). A real save that
  packs larger could not be played.
- A decision may take 30 s once its owner's game has reached that tick, and 90 s in all.
- Illegal team B picks are dropped together, and an illegal tech alone. design.md does not say which, so check it before a mixed match.
- When the game's own default is odd, the owner sends -1, which is legal nowhere, so both games keep their own value.

## Steps (EditMode, final run)

| Case | Most steps in a frame |
|---|---|
| 120 hostile messages, 9 phases x 8 kinds of flood | 8,993 (limit 10,000) |
| A normal match while it plays | 1,071 |
| A normal match, working on the Start | 8,671 |
| A flooding crowd, frame with work on the Start | 12,255 |
| The worst Start that is accepted | 15,803 alone, 17,851 with a crowd |

The last two rows are over 10,000. They stay under the 20,000 steps below which ModBudget never stops a mod for time.

## Red to green (off-Unity runs of the same test sources)

| Step | Red | Green |
|---|---|---|
| Codec | 12 of 12 fail, no library | 12 pass |
| Controller | 145 fail | 169 pass |
| Floods and budget | 27 fail, later 5 | 251 pass |
| Small breaks | 37 of 109 went unseen | 280 pass; the 37 are now caught |

The 72 breaks caught in the first round were not run again after the last edit.

## Gates, on edff2773f

- `tools/unity.sh check`: compile ok.
- `check-test-filter.py`: ok, selects the one changed class.
- `tools/unity.sh test EditMode ...`: 534 tests, **530 passed, 0 failed, 4 skipped**. MultiplayerBlitz: 280 passed, none skipped
  (vectors on). The 4 skipped are MultiplayerMod (3) and MultiplayerPresence (1), which need the relay's binary or vectors.
- `check-privacy.py`: clean.

## Left in .scratch/mp-plugin-blitz

Logs of the runs above, `editmode-final.xml`, `mutate.py` with its results, and `harness/` with `t.sh` (runs these tests outside
Unity; its sources come from mp-plugin-duels, and it rebuilds its own bin folder).
