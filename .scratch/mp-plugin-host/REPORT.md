ready b15ed706a

# mp-plugin-host: the host's role is taken over when the relay offers it

**One existing test fails and needs the lead's decision.** `MultiplayerModTests.DesktopChannelsAreDroppedAndOffersDeclined`
expects "decline, unable" for an empty offer in a Wander room. Item 2 and vector row 7 require "accept" for it. The file is
outside this lane's scope, so it is unchanged. `.scratch/mp-plugin-host/for-the-lead.patch` (not in git, not applied) has the
new expectation and the README bullet that is no longer true; `git apply --check` passed.

## What is there
- `lib/handover.lua`: the judge (7.7, rows 1 to 11), HostCtx, probes, `transfer(to)`, `acts_as_host()`. What the link refuses
  goes out from a later frame, judged anew.
- `main.lua`: accepts in Wander rooms, declines on the way out of a room, tells the player (window, toast when elected).
- For mp-plugin-coop: put `battle_capable`, `in_battle` (and `fiend_capable`) into `handover.game`; call `handover:say_ctx()`
  right before relaying a Start; the room's "settled" event carries outcome, why, reason and from.

## Results (real relay on loopback)
- Vectors: 57 of 57 through the judge; from room messages to the wire 51 answered, 6 outside a room (nothing is sent).
- `tools/unity.sh check`: exit 0. check-test-filter: ok. check-privacy: clean.
- The brief's filter: **exit 8, 297 total, 296 passed, 1 failed** (above), 0 skipped.
- `MultiplayerHandover` alone: exit 0, 43 of 43.
- Item 2 was committed after a run that left the failing test out by name (286 of 286); its commit message says so.
- Worst frame: **17,973 steps**, only 27 under the 18,000 limit. The new floods reach 18,043 on the Lua from before this
  lane, so `TAKE_WORK` is 15,300 (was 15,500).

## Merging
- chat (0e6f621e7) and marks (ff8245f86) conflict in `main.lua`; coop merged cleanly in a trial.
- chat: keep `work = handover:answer(now)` first in the frame, drop the later call, and make each branch after it add to `work`.
- marks: both lanes changed the TAKE/WORK line. Measure the steps again after either merge.

## Not done, not verified
- No player run: EditMode only.
- The battle side of 7.6 (paused clock, seats, Go on its echo, ending battles at a fallback) is for the co-op lane.
- No "Make host" button: `transfer()` exists, nothing in the window calls it.
