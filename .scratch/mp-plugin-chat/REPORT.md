ready 77390fe08 (after it only the README and this report)

# B608 mp-plugin-chat

Chat for the bundled multiplayer mod. Review 1 failed it (code: 1 blocker, 6 major, 6 minor; pictures: 2 major, 3 minor).
All of them are fixed but C11, which stays as it is by the lead's ruling. Review 2 found 1 major and 4 minor, review 3 1 major and
3 minor: see the next two sections.
Each finding with its test, its numbers before and after and its commit: `fix-1.txt`. Before this round: `sync-1.txt`.

## After Review 3

R3-1 and R3-2 are fixed. R3-3 and R3-4 were not in the brief and are untouched. Not reviewed again yet.
Steps: old Lua (143a477af) against the new, same tests, outside Unity on Unity's Mono. Limit in the tests 18,000; stopped from 20,000 on.

| Finding | Commit | Test | Before | After |
|---|---|---|---|---|
| R3-1, one member floods, the room chats | f586ccbb7 | `OneSenderAtTheRelaysLimitsWithChat...` (32 cases: 4 floods, 10 and 30 fps, rooms of 8 and 16) | 25 fail, in 13 the link closed; most 20,173 | 32 pass, 17,645 at most |
| R3-1, one to three long `/dm` in a row | f586ccbb7 | `ALongDmWritten...` (now 24 cases, with 100 ms) | 5 fail, 18,528 | 24 pass, 17,401 at most |
| R3-1, more lines than can be read | f586ccbb7 | `LinesThatFindNoRoom...`, `AFullRoomThatSays...` (5 cases) | 1 fails, 4 hold what must stay | 5 pass |
| R3-2, stored list | 77390fe08 | `WhatIsNoName...`, `ALongStoredBlockList...` (7 cases) | 7 fail | 7 pass |

- Red: 38 of these 68 cases fail on the old Lua. Green: 68 of 68. The R3-2 cases fail there at `heard_of` already, one step before
  the stop the review saw. After the first red run the flood test was made longer at 10 fps (55 s) and the test for too many lines
  was rewritten to fit the fix; the red run above is of the final tests.
- Unity on 77390fe08, loopback relay and TLS peer: **423 passed, 0 failed, 0 skipped**, exit 0 (MultiplayerChat 169, MultiplayerPresence
  77, MultiplayerMod 146, the five guards 31). Most steps printed: 17,980, a flood of poses without chat. The chat and proto2 vector
  files were set besides the brief's variables, since the chat vector test skips itself without them.
- `check-privacy.py` and `check-test-filter.py`: exit 0. `unity.sh check`: "FFXU compile ok", exit 0
  (68 minutes in the build queue; the code is that of 77390fe08, the README alone changed meanwhile).

**What changed for R3-1.** It is more than a price, since the brief also asks that the link holds. With the prices and the hold-back
alone no frame went over, but the link still closed at 10 fps: unread chat lines kept everything else from being taken.
- Each kind of message is counted at what it takes (they were up to 46 steps too cheap), and taking holds back half of `CHATTING`.
- Long relays that nobody reads are looked at once. Who leaves and joins over and over keeps the same places in the queue.
- **New for the player:** at most 256 chat lines wait. More are let go, and their scope says once "Earlier messages were missed."
  Our own lines are always read. At 30 and 60 fps a full room that says all it may loses none (tested).

**R3-2.** Only text counts as a blocked name. The stored count is not read any more: the names are counted after loading, 64 a frame,
and what is no name is taken out of the list.

**Still open, for the lead:**
- **The link still closes in one case with one flooding member**: 10 fps, a full room of 16 that talks, and this player writing long
  `/dm` lines. With one every 4 s in 2 of 24 probe runs of 40 s, with three every 4 s in 24 of 24, after 11 s at the soonest. The old
  Lua closed in all 48, after 5 s at the soonest. Not in a room of 8, nor at 33 or 66 ms. The mod was never stopped. The README says so.
- Two members or more who flood at 10 fps still close it, as before, and so do four with relays of 3,000 bytes at 30 fps.
- In probes of 5 minutes the leave-and-join flood reached 18,112 steps in a few frames (room of 16, 10 fps); the rest stayed under 18,000.
- Loading takes 17,966 steps now, 34 under the limit of its test.
- No player was built or started this round.

## After Review 2

N1, N2, N3 and N5 are fixed. N4 (the plate behind a name, in `Runtime/`) is left, as the brief says. Not reviewed again yet.
Steps in the table: old Lua (d7980b70a) against the new, same tests, outside Unity on Unity's Mono. Limit 18,000.

| Finding | Commit | Test | Before | After |
|---|---|---|---|---|
| N1 queued `/dm` | 717c3910b | `ALongDmWrittenInAFullRoomsBursts...` (6 cases) | 19,064 to 20,800, mod stopped in one case | 17,914 at most |
| N2 loading, 256 names | 30e16da31 | `LoadingWithAFullBlockList...` | 26,349 | 17,890 (the same with none) |
| N3 `/block`, 255 names | 30e16da31 | `ABlockWithALongBlockList...` (2 cases) | mod stopped in both | 17,607 at most; 4,686 in a quiet room |
| N5 the `/` key | 4859cc294 | `TheSlashThatOpensTheField...` | "block yuna" said to World | Yuna blocked, nothing said |

- Red: 13 of these 14 cases fail on the old Lua. The 14th, `AnotherKeyThatOpensTheField...`, holds what must stay. Green: 14 of 14.
- Unity, 4859cc294, loopback relay and TLS peer: 361 passed, 0 failed, 0 skipped, exit 0 (MultiplayerChat 107, MultiplayerPresence 77,
  MultiplayerMod 146, the five guards 31). Highest step count printed: 17,942, in a presence test without chat, as before.
- `unity.sh check`, `check-test-filter.py`, `check-privacy.py`: exit 0. No player was built or started this round.
- Found on the way, fixed in 717c3910b: "Earlier", clicked in the moment between a room change and the next drawing, stopped the mod.

**For the lead:**
- Who presses `/` and types "hello" now gets "There are /who, ... To say this, take the / away." The line stays in the field and is
  not sent. Plain talk needs that slash deleted, or the Write button. L would open an empty field, but is only used when `/` is taken.
- `WhatIsWrittenIsSaidInTheScopeThatIsOpen` expected an empty field after the key. It expects "/" now.
- The block list is stored in another form. Names blocked with an earlier build of this lane are forgotten; no landed build has any.
- 256 blocked names of 128 plain letters each are over the store's 64 KiB, and the mod's whole store is then lost. The relay lets a
  name have 24 characters, so only one that breaks its own rule can bring that about. The old form held them.
- One of review 2's probes took 18,109 steps: Chat switched off and on in a flood heavier than the relay allows. Since round 3: 16,726.

## What changed in round 1

- A long line is tidied over frames (C1); a join no longer walks the held lines (C2)
- Chat off ends it at once, at the relay too (C3, C9). DMs come from nobody until opened (C4)
- `/block` takes older lines and the bubble too (C5) and says when nobody of that name was met (C12)
- Speech over a head stands in quotation marks (C6); dark player colours are lifted to a contrast of 4.5 to 1 (V1)
- Battles and loads pause the 3 s of a new region instead of starting them again (C7)
- No chat window, and no key, in cutscenes, talks and battles (V4, V2)
- A new Who list has nobody picked (C8), a lost search ends (C10), only Who is lit in its view (V5)
- Odd characters from a relay are taken out (C13); "no region" is said once (V3)
- Found on the way: loading the mod had come to 27,700 steps, over the 20,000 that are free. It is 17,897 now, with a test

Scope: the mod's Lua and README, `MultiplayerChatTests`, `MultiplayerPresenceTests`. Nothing in `Runtime/` or `native/`.
The mod stays `enabled = false` and Chat stays off by default.

## Tests

- Whole filter in Unity on 0e6f621e7, loopback relay and TLS peer: 658 passed, 0 failed, 0 skipped, exit 0.
  dc43d241e after it changes one number in the mod's README
- Worst frame: 17,942 steps (limit 18,000). Enter on a long line: 4,632 at most, was up to 68,000. A join with 200 lines held:
  17,101, was 19,827
- `unity.sh check`, `check-test-filter.py`, `check-privacy.py`, `unity.sh build linux64`: exit 0

## Live

Two hidden players on x-left, own relay on 127.0.0.1, two runs, both PASS; the second with the player built from dc43d241e.
Seen: 11 lines of 200 letters sent without a stop, dark names by day and in the dark, quoted speech, `/block` and its undo,
Who's buttons, a cutscene with its Skip button free and the window back after it.
Pictures (not in git): `.scratch/mp-plugin-chat/live/fix1/`.

## Not verified

- Live: C2, C7, C8, C10, C13, V3, the key in a battle, long lines of emoji or kanji (tests only)
- Turning Chat on or off in Settings by hand: the live copies had its default changed
- A real keyboard (keys were X events), a pad, an input method, Windows, a desktop player

## For the lead

- DMs closed by default: who writes to somebody gets no answer by DM until they open theirs. The README says so
- The window is away in every talk without control too, not in cutscenes alone: the cutscene bit goes off with each subtitle
- Little room is left under 18,000: 20 steps in the worst flood, which has no chat in it, and 34 when the mod loads
- Not this lane's: in run 2 FFXU stopped the bundled smart-autobattle mod as it loaded ("over its 100 ms budget")
- API gaps: `on_key` does not keep the key from the game; a mod is not told that its field lost the keys; no language getter;
  no tag over the own leader; a crash loses the blocks of that session, since a store is written when the mod stops

Left in `.scratch/mp-plugin-chat/`: notes, scripts, test logs, the cited pictures. Of this round: `fix2-*.log`, `fx2/` (scripts, `red.log`,
`green.log`, `probes.log`). Of round 3: `fix3-*.log`, `fx3/` (the rig, its probes in `Probe.inc`, `red.log`, `green.log`, `seeds2.log`,
`dm-head.log`, `dm-fin.log`).
