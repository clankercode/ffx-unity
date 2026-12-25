land
Reviewed at 49b238ed8, code at 5580a52e0 (Opus 5.6 xhigh independent review 3, focused on C1 and C4 of Review 2)

# Review 3: mp-plugin-marks

0 blockers, 0 majors, 3 minors. **C1 and C4 are fixed.** None of the minors has to be fixed before landing.

"Previous mod" is c31c724e2, "base" is 8367fbdb4 (before this lane).

| # | Class | What |
|---|---|---|
| N1 | Minor, new | In a full room at 15 fps or less, the names of the others' places are not read while 13 or more walk |
| N2 | Minor, new | A host's settings flood plus about 10 other room messages a second can still close the link after minutes |
| C3 | Minor, from Review 2 | `README.md` is still out of date; the lane leaves it for the merge |

## C1: fixed

The committed test, run by me against both mods (16 members, 10 fps, 180 s):

| Flood | Previous mod | Now: waiting after 5 s, then every 30 s, and at the end | Most steps |
|---|---|---|---|
| settings, 1 in 5 a mark | closed at 38 s | 465 6 6 6 6 6 23 | 17,701 |
| settings, 1 in 10 | closed at 29 s | 542 0 23 0 38 0 22 | 17,571 |
| junk, 1 in 5 | closed at 141 s | 349 0 0 0 0 0 6 | 17,535 |
| junk, 1 in 10 | closed at 83 s | 399 0 0 0 0 0 0 | 17,591 |

**Adversarial mix.** The same floods, most of them with half of the marks malformed (six kinds), a member leaving and rejoining up to 6
times a second, renames and link changes, and some with host probes:

| Runs | Result now |
|---|---|
| 24 cases, 16 members, 10 fps, 180 s | none closed (previous mod: 12 of 24 closed) |
| 6 cases, 10 fps, 20 minutes | none closed, at most 45 waiting at any look after the first |
| 24 cases, 15 to 30 fps or 8 to 14 members, 180 s | none closed |
| the lane's 24 one-sender mixes, made 600 s long | none closed |

**Frame budget.** No frame of any run reached 18,000 steps.

- The worst was **17,944**, in my model runs below. That leaves 56 steps, so the margin is still thin.
- Review 2's own 240 mixes (its C2): now 17,695 at most and no frame over. It had 18,165 and 5 frames over.

**No valid message is lost.** 60 random runs mixed about 16,000 valid messages into the floods: joins, leaves, renames, links, host
changes, handovers, settings, places and marks. Afterwards the mod's room was compared with what was sent last: **60 of 60 right**.

- The comparison came after 3 s in which nobody walked. While everybody walks, place names lag: N1.
- Host probes were answered after 5.4 s at most; the relay gives up on a host after 12 s. The previous mod took up to 48.8 s.
- By reading: only relays over 512 bytes are now skipped by their type, and nothing in this version reads one that long.
  `room:open` raises that limit for a channel that allows more. **For the Stage 2 merge:** a long message on a channel that is not
  opened this way, such as a Battle Start, would be ignored.

**The price, as the lane reports it.** Marks and poses come late during such a flood. I got the same table; the worst case is settings
with 1 in 10, where 2 of 18 waypoints of another member showed before the next one.

## C4: fixed

`REPORT.md` has no absolute or machine-specific path, the commits add none, and line 1 names 5580a52e0. `check-privacy.py` is clean.
Every figure of the report that I ran again came out the same.

## Minors

### N1: place names are not read in a full, walking room at a low frame rate

`main.lua:511`. Nobody floods here; each member sends 15 poses a second.

| | Base | Now |
|---|---|---|
| 16 members, all walk, 10 or 15 fps | read after 0.1 s | **not read in 120 s** |
| the same, 20 fps or more | read at once | read at once |
| 16 members, 12 walk, 10 fps | not run | read after 0.3 s |
| 8 members, 10 fps | read after 0.1 s | read after 0.1 s |

- **Not from this fix:** it began with c0c62c74d, this lane's arrows. Reviews 1 and 2 missed it.
- **Cause:** the marks' share is taken first, the poses fill the rest, and a place that finds no room never asks for any (`owed`).
- **Why Minor:** nothing is lost. The newest name is kept, and all 15 were read within 28 frames once back at 30 fps. Only the place on
  a member's card is old. A room has 8 players, so it also takes at least 6 watchers who send poses.
- **Fix:** let a waiting place add to `owed`, or give it a turn as the marks have. Measure the floods again after it.

### N2: the reserve for other messages is small

A host floods settings at the relay's limits (16 members, 10 fps) while others cause room messages:

| Other messages | Previous mod | Base | Now |
|---|---|---|---|
| up to 5 a second, 20 minutes, 8 runs | not run | not run | drains |
| 10 a second, seed 45 | closed at 35 s * | open, 1,172 waiting | closed at 504 s |
| 10 a second, seed 55 | closed at 34 s * | closed at 354 s | closed at 229 s |
| 5 host changes a second | closed at 40 s | open, 367 waiting | closed at 168 s |

\* With longer names than the relay allows. With those names the mod now closes at 442 and 448 s, and the base stays open.

It takes more than one member, and `README.md` already says that several at once can close the link. Two full floods close all three
versions within 3 s. Measure this again after the merge with the chat lane, which adds such messages.

### Seen, no findings

A member's own malformed mark can push out their valid one that still waits, because only the newest is kept. It affects only who sends
it, and the previous mod does the same.

A game that stands still for 8 s during such a flood loses the link, in all three versions: more arrives than the inbox holds (4 MiB).

## Checks run

| Check | Result |
|---|---|
| `git status --short`, before and after | clean, HEAD 49b238ed8 |
| `tools/unity.sh check` | exit 0, "FFXU compile ok" |
| `tools/tests/net_relay_tests.sh` with the brief's filter, a relay on 127.0.0.1 | exit 0: **342 total, 342 passed, 0 failed, 0 skipped** |
| `python3 -I tools/check-privacy.py`, before and after | exit 0, "privacy: clean" |
| `python3 -I tools/check-test-filter.py` with that filter | exit 0, all 3 classes selected |

- **By class:** Marks 88, Mod 146, Presence 77, UiOrder 11, QuitCodes 9, SelfTestRetapGuard 8, FloatSortGuard 2, AllocationWindowsRule 1.
- **Neither vector file exists at the brief's path.** I used the files the lane used: `mapmark-vectors.json` from the mp-minimap notes
  and `presence-vectors.json` from the relay's checkout. The script also needs `FFXU_TEST_RELAY_BIN`, which the brief leaves out.
- **My first run was stopped by me** after 50 minutes in the queue for a build slot, before anything had started. The second ran the
  tests first, then the compile check.

## How the probes ran, and what was not checked

- The probes ran outside the editor, under Unity's Mono with a stubbed engine. For the four C1 floods this gave the same waiting and step
  figures as my editor run.
- Mistakes in my own probes gave some wrong results at first (a name, missing arrows, unanswered probes). I corrected them and ran
  those cases again. One 20-minute run (seed 35, 10 a second) broke off for the same reason and has no result.
- Nothing was run in a player, and no flood was sent over a real relay.
- The merge with the chat lane was not built or measured.

Besides this file and `DONE-R3.txt`, I left my logs, scripts and probe source in `.scratch/mp-plugin-marks/r3/` (ignored by git).
