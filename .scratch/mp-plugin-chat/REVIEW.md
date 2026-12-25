land
Reviewed at 513f2ae87 (Opus 5.6 xhigh independent review 4, only `143a477af..513f2ae87`)

# B608 mp-plugin-chat, review 4 (fix round 3), 2026-12-25

0 blockers, 0 majors, 4 minors. R3-1 and R3-2 are fixed, and I found no regression that should hold the landing.
**One thing must change when Stage 2 is integrated** (next section): it is no fault of this lane, but it will not show as a merge conflict.

"Rig": the lane's tests and my own probes on Unity's Mono outside Unity, in `/tmp/b608-r4`. A handler can be stopped from 20,000 steps on.

## For Stage 2: relays over 512 bytes are dropped before any channel sees them

`main.lua`, `take_messages`: in a room, a Relayed of over `LONG` (512 bytes, the whole body) is counted as ignored and never reaches `room:skim`.

- **Harmless here:** the two open channels take 256 bytes at most, an announce 512.
- **Tested:** with a channel opened for 1,900 bytes, a body of 512 is kept and one of 513 is lost. The old Lua kept both.
- **Who needs more:** Battle Start (up to 34 KiB, over `ROOM_BODY` too), the fiends' Set (931 bytes), the scene mirror (1,908 bytes).
- **It merges silently:** `git merge-tree` with mp-plugin-fiends and mp-plugin-scene gives no conflict in `main.lua`, and the skip stays in.
- **To do then:** let the skip ask the open channels for their `most` first, and test one long body on each such channel.

## Review 3's findings

| Finding | State | What I checked |
|---|---|---|
| R3-1 prices | Fixed | 36 kinds of message, rooms of 8 and 16: none takes more than about 4 steps over what it is counted at (was up to 46) |
| R3-1 hold-back | Fixed | 32 flood cases: 17,645 steps at most. 24 `/dm` cases: 17,401 at most. No link closed. See R4-2 for mixes |
| R3-1 256 lines | Fixed | The notice comes once per gap, at the right place; our own line is always kept, in the floods too |
| R3-1 new queue | Correct | 60 random runs of joins, leaves, updates, links, hosts, settings and lines: members, host, settings and chat were right in all |
| R3-2 stored list | Fixed | 17 lists written into the real store file, each with 5 wrong counts: the mod ran in all 85, no entry that is not text was left, `/block` and `/unblock` worked. The old Lua stops on `true` and on `42` |

- **The new tests do test it:** 38 of the 68 new cases fail on the old Lua, 68 of 68 pass on the new. Same numbers as REPORT.md.
- **Random mixes, 920 runs** (one member at the relay's limits, the room chats, the player acts in most): the mod was never stopped.
- **Same 130 seeds, old against new:** link closed in 58 against 2; frames of 18,000 steps or more 1,130 against 9.
- **Link closed in 24 of the 920**, all at 10 fps in a room of 16 with the player acting. In that same setting without the player: 0 of 90.
  This is the case the README names, so I do not count it against the lane.

## New findings, all minor

### R4-1 At 10 fps in a flood, everything else waits behind the chat lines

Up to 256 lines stand in the same queue as the rest, and a flood leaves little room to read. One member floods, the room says all it may:

| 100 ms a frame | Old Lua | New Lua |
|---|---|---|
| Room of 8, relays of 3,000 bytes | link closed after 20 s | own line and a new host known after up to 24 s |
| Room of 8, SetState | up to 12 s, link closed after 84 s | up to 21 s |
| Room of 16, both | link closed after 7 to 13 s | link holds for 5 minutes, waits of up to 150 s |

- **If we host** on a relay with handover, no HostAlive that counts went out for 28 to 60 s. The relay gives the room to another after 12 s.
- **Not affected:** 33 ms (0.4 s; probes answered within 2 s), and 100 ms without a flood (HostAlive gaps of 5 s at most; the old Lua had 18 s).
- With a room that says one line a second it is 1 s (8 members) and 4 s (16).
- It is better than losing the link, so it need not hold the landing. The README should say it. A cure would be to read what is not chat first;
  `PATIENCE` back at 3 does not help (tried).

### R4-2 The 18,000 is not always kept in mixes

Most seen: 19,060 steps, in 237 frames of all runs 18,000 or more. Typical cause, from a trace: a frame that takes its full share in which our
region changes as well. What comes after presence then took 1,719 steps, and only half of `CHATTING` (400) is held back for it. The prices were
right in that frame. A step of a long line also took 5,259 (some 350 of it the start of any frame) where 4,500 are counted. If both met, I
estimate about 19,500: still under
20,000, but with little to spare for whatever Stage 2 adds to the frame.

### R4-3 The README names only long `/dm` lines as what closes the link

In 1 of 40 runs it also closed when the player only wrote lines to the open scope, some of them of 200 wide letters. "Long lines" would be right.

### R4-4 An empty name in an edited store hides the chat's own notices

`"yuna": ""` or an empty key counts as a name. After the next `/block` the answer ("Blocked ...") is gone from the window: notices have the name
"", so `sweep` takes them out (cause read from the code). The mod runs on. Fix: `count_blocks` and `is_blocked` ask for `name ~= ""` too.

Still open from before, left on purpose: R3-3, R3-4, N4.

## Checks I ran

| Check | Result |
|---|---|
| `git status --short`, before and after | clean, HEAD 513f2ae87 |
| `python3 -I tools/check-privacy.py` | "privacy: clean", exit 0 |
| `python3 -I tools/check-test-filter.py` with the brief's filter | ok, selects all 3 classes, exit 0 |
| `tools/unity.sh check` | "FFXU compile ok", exit 0 |
| `tools/tests/net_relay_tests.sh` with the brief's filter (relay, TLS peer, all three vector files) | **423 passed, 0 failed, 0 skipped**, exit 0 |
| `git merge-tree` with `ffxu-dev` (f47c7f904) | no conflict; the merged tree was not built or tested |

MultiplayerChat 169, MultiplayerPresence 77, MultiplayerMod 146, the five guards 31. Most steps printed: 17,980.
Results: `.scratch/unity-EditMode.b2OWp5GZ.xml`.

Scope: the mod's Lua and README, `MultiplayerChatTests` and the report. Nothing under `Runtime/`, `native/` or the settings folders since the
merge base. `enabled = false` stays in `mod.toml`.

## Not checked

- No player was started. The step counts and waits are from the rig; Unity ran the lane's own tests only.
- Two or more flooding members (documented as closing the link).

Left behind: `/tmp/b608-r4` (probes, logs, private Lua copies) and the test run's own files in `.scratch/`. Relay and TLS peer are stopped.
