ready dc43d241e

# B608 mp-plugin-chat

Chat for the bundled multiplayer mod. Review 1 failed it (code: 1 blocker, 6 major, 6 minor; pictures: 2 major, 3 minor).
All of them are fixed but C11, which stays as it is by the lead's ruling. Not reviewed again yet.
Each finding with its test, its numbers before and after and its commit: `fix-1.txt`. Before this round: `sync-1.txt`.

## What changed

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
- Little room is left under 18,000: 58 steps in the worst flood, which has no chat in it, and 103 when the mod loads
- Not this lane's: in run 2 FFXU stopped the bundled smart-autobattle mod as it loaded ("over its 100 ms budget")
- API gaps: `on_key` does not keep the key from the game; a mod is not told that its field lost the keys; no language getter;
  no tag over the own leader; a crash loses the blocks of that session, since a store is written when the mod stops

Left in `.scratch/mp-plugin-chat/`: notes, scripts, test logs, the cited pictures.
