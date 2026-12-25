ready 14aeb1facc9c389f602950ff4b28a5646849b72f

# mp-plugin-blitz: blitzball duels, channel 10

`lib/blitz.lua` has the wire codec and the match controller; `MultiplayerBlitzTests.cs` tests both. Nothing loads the library
yet: `main.lua`, `mod.toml` and every other file are untouched, and the bundled mod still drops channel 10 and advertises
neither 0x01 nor 0x02 (a test holds it to that).

**Not tested:** a real game, a real relay, a live desktop player. The game side in the tests is a fake that runs ticks and holds.

## Fix round 1 (REVIEW-R1.md: 3 majors, 8 minors, all fixed)

| # | Now |
|---|---|
| M1 | Every Decide of team B's has Breakthrough, Action and Pass to. A dribble carries the AI's own Pass to; an odd 20 s default carries -1 three times. |
| M2 | `on_seeded` and `on_decision` without a match ask for a refused release again, each tick. |
| M3 | The frame that unpacks a Start takes at most 16,702 steps with 128 of a crowd and 2 of the opponent (was 20,821), with no stop. See "Steps". |
| m1 | Nobody stays unread after the frame that was for; `reset()` clears it too. |
| m2 | Nothing counts while `room.replaying`, or with `on_wire(from, payload, true)`. |
| m3 | A back-out once the Start is loaded goes out as End 3 (called off), not Decline 5. |
| m4 | A forfeit lets go of our game at once but ends the match on its relay echo, or after 10 s without one. |
| m5 | The challenger waits 22 s for an answer, the accepter 20 s. |
| m6 | A listener may end the match inside "loading" or "out_of_step"; nothing is loaded or sent after that. |
| m7 | Our own Start over 10 KiB packed is called off before it is sent or loaded. |
| m8 | Hashes no longer count towards the 40 messages. The first 6 and the newest of a frame are compared, so a Decide or End behind 110 of them is read. |

**M1 and m3 against the desktop's own code** (the reviewer's compiled probe, not a live game): a whole FFXU match of 32 messages was
read and all 5 Decides taken, the dribble too. The three-entry odd default was taken. An End 3 closed the match before and after the Go.

**Two changes the interface sees:** after `forfeit()` the match stays "playing" with `gave_up` set until "closed" comes. A dribble's
picked Pass to that is not the AI's own is refused ("That does not go together.").

## Commits

| Commit | What |
|---|---|
| 398a2d65e | the messages of channel 10, read and written |
| ff673b331 | from an invite to full time, two games in step |
| db39f8027 | floods, slow games and the work of a Start |
| edff2773f | tests for what small breaks got past |
| e06e2b58f | review 1, three majors and eight minors |
| 7b8f6dd67 | tests for what small breaks of the fixes got past |
| 14aeb1fac | one of those tests, made to see its break |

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
- Call `on_wire` for each relay, our own included, in order. Forward `on_left`, `leave` and `reset`.
- **Give `blitz:tick(true)` its own `ffxu.on("frame")` handler**, after the one that reads the messages. Each handler has its own
  20,000 steps. The `true` tells the library so.
- **Without the `true`** (one handler for all) a Start of over about 6 KB packed waits while anybody else talks on the channel in every
  frame. If that never stops, the match is called off after 263 s. A shorter one goes through.
- `blitz:due()` is the most the next `tick()` takes when there is work on a Start, 15,932 at the 10 KiB cap. 0 means an ordinary
  tick, under `blitz.TICK_STEPS` (2,000).

## Choices of this lane, not in design.md

- **A Start whose block packs to over 10 KiB is refused**; the wire allows 32 KiB. 32 KiB of empty deflate blocks cost about 32,600
  steps. The longest Start-sized battle frame in the desktop captures was 8,999 bytes (lengths only were read). A real save that
  packs larger could not be played.
- A decision may take 30 s once its owner's game has reached that tick, and 90 s in all.
- Illegal team B picks are dropped together, and an illegal tech alone. The review found the desktop does the same.
- When the game's own default is odd, the owner sends -1 at each site it must name, which is legal nowhere, so both games keep their own value.

## Steps (EditMode, final run)

| Case | Most steps in a frame |
|---|---|
| The worst 10 KiB Start, alone | 15,869 |
| The worst 10 KiB Start, 128 of a crowd and 2 of the opponent, one handler | 16,309 (limit 18,000) |
| A 6,100-byte Start, the same crowd, one handler: the most of any | 16,702 (limit 18,000) |
| `tick(true)` in its own handler, the worst Start, 128 of a crowd and 60 of the opponent | 15,892 (`due()` says 15,932) |
| `tick(true)` in its own handler, no Start, any flood | 1,829 |
| The challenger's own Start, its dearest frame | 8,664 (`due()` says 8,800) |
| 120 hostile messages, 9 phases x 8 kinds of flood | 9,397 (limit 9,500) |
| A normal match: working on the Start, then while it plays | 8,713, then 1,157 |

With one handler and a crowd in every frame, the 10 KiB Start is unpacked once the crowd stops (the 6,100-byte one after 12 frames).
With its own handler it is loaded in 3 frames, crowd or not.
The clock never stops a mod below 20,000 steps in a handler.

## Red to green (off-Unity runs of the same test sources)

| Step | Red | Green |
|---|---|---|
| Codec | 12 of 12 fail, no library | 12 pass |
| Controller | 145 fail | 169 pass |
| Floods and budget | 27 fail, later 5 | 251 pass |
| Small breaks | 37 of 109 went unseen | 280 pass; the 37 are now caught |
| Fix round 1 | 95 of 390 fail on the old library, 7 of them only for want of `TICK_STEPS` | 390 pass |

Fix round 1 also broke its own lines in 49 small ways: 6 went unseen. Five are caught by new tests; the sixth was code nothing needed,
now removed. All 48 that remain are caught. The 72 breaks caught in the first round were not run again after its last edit.

## Gates, on 14aeb1fac

- `tools/unity.sh check`: compile ok.
- `check-test-filter.py`: ok, selects the one changed class.
- `tools/unity.sh test EditMode ...`: 644 tests, **640 passed, 0 failed, 4 skipped**. MultiplayerBlitz: 390 passed, none skipped
  (vectors on). The 4 skipped are MultiplayerMod (3) and MultiplayerPresence (1), which need the relay's binary or vectors.
- `check-privacy.py`: clean.

## Left in .scratch/mp-plugin-blitz

Logs of the runs above (`*-final.*` of the first round, `*-fix1.*` and `fix1-*.txt` of this one), `mutate.py` and `mutate-fix1.py`
with their results, and `harness/` with `t.sh` (runs these tests outside Unity; its sources come from mp-plugin-duels, and it
rebuilds its own bin folder).
