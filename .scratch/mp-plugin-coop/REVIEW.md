land
Reviewed at 55fb4d7fc (code 7b3dc6a99), against 7e5aa67e0 (Opus 5.6 independent review 5, limited to E1 and what its fix touches)

# Review 5: mp-plugin-coop

0 blockers, 0 majors, 0 minors.

E1 is closed. A muted sender stays muted while a word on who hosts waits to be read. No new findings. All 813 tests pass in Unity.

File names are relative to `unity/FFXUnity/Assets/StreamingAssets/mods/multiplayer/`. "Probe" means tests run by the lane's quick runner outside Unity, on
copies of the committed mod. "Flood" means one member at the relay's limits with battle messages that are no Start.

## E1: closed

| Asked | Result |
|---|---|
| `hears` refuses who is muted while `ear.ids` is nil | Yes, `lib/battle.lua:369`: `deaf` is asked first |
| Anybody left out who was heard before? | No. `lets_in` (`:345`) already refused the same members, after the costly second look. When `ids` is set, `listen` has taken them out of it (`:314`) |
| `self.deaf` is always a table | Yes. It is set in two places only, `reset()` (`:105`, called by `new()`) and `count_anew()` (`:332`), each time to a new table |
| `self.ear` is never nil in `hears` | Yes. Its one caller (`main.lua:556`) asks for `battle.ear` first, and nothing between them changes it |
| The mute ends with the room | Yes. `left()` goes through `close()` to `reset()`. When there is no `ear`, a room of battles begins with `hear_battles()`, which resets too |
| The mute ends with the battle | Yes. The host's next Start or Go counts anew, and a muted host is heard again after 8 s, as before |

**The new test covers E1.** It has player and host, 3 members, 10, 12 and 15 fps, 3,440 bytes, one `HostChanged` after 1 s, and 60 s. The first burst is 600
messages and the mute comes after 160, so the sender is always muted before the word is taken. I ran it on both versions of the mod:

| Who floods | Without the fix, 10 / 12 / 15 fps | With it |
|---|---|---|
| player | closed after 7 / 11 / 29 s | open, worst frame 16,332 |
| host | closed after 8 / 11 / 37 s | open, worst frame 16,465 |

These are the figures `REPORT.md` gives.

## Probes

| Probe on HEAD | Cases | Links closed |
|---|---|---|
| One `HostChanged` after 1 or 12 s: to another member, to the flooder, to nobody, or away and back 5 s later. Player and host, 40 to 5,000 bytes, 3 and 4 members, 10 to 15 fps, 90 s | 576 | 0 |
| Review 4's hand-over (`HostPending`, `HostSettled`), once and every 5 s, 3 and 4 members, 10 to 15 fps | 48 | 0 |
| Review 4's stalled host, 3 and 4 members, 10 to 15 fps | 12 | 0 |
| D1's flood without any word, 3 members, 10 to 20 fps, in a battle and without one | 24 | 0 |
| Muted, then a new room, with and without a word still waiting, joined at once or later | 16 | 0 |
| Muted, another host, the battle ends, the next battle | 4 | 0 |

- In the last two rows the next battle is shared by all three, and who was muted plays in it.
- 12 of the 576 cases, run on 7e5aa67e0 too, all close there (7 to 37 s).
- 128 cases of the first probe at 30 and 60 fps end the same with and without the fix: the same turns, sharing and mutes.
- No mod was stopped. The worst frame in all probes was 16,770 steps.

## Seen, and not counted

Rooms of 8 and 16 members at 10 fps still close links at 3,440 bytes. This is the deferred load. At 15 and 20 fps, and at 1,500 bytes, none closed (48 cases, with one
`HostChanged` or no word). At 10 fps and 3,440 bytes:

| Members | One `HostChanged` | `HostPending`, `HostSettled` | No word at all |
|---|---|---|---|
| 8 | open for 120 s | closed after 105 and 111 s | closed after 97 and 118 s |
| 16 | closed after 20 and 24 s | not run | closed after 15 and 18 s |

A word no longer makes it worse. Before the fix, one `HostChanged` closed 16 members after 6 and 7 s, and 8 members (player) after 7 s.

## Checks run

| Check | Result |
|---|---|
| `git status --short`, before and after | clean, HEAD 55fb4d7fc |
| Files changed since 7e5aa67e0 | `lib/battle.lua` (the line and its comment), `MultiplayerCoopTests.cs` (36 lines added, none removed), `REPORT.md`; nothing else |
| `mod.toml` | `api = 60`, `enabled = false`, unchanged |
| `python3 -I tools/check-privacy.py`, before and after | exit 0, `privacy: clean` |
| `check-test-filter.py --base 8367fbdb4`, with "Multiplayer" and with the full filter | exit 0, `MultiplayerCoopTests` selected |
| `tools/unity.sh check` | exit 0, `FFXU compile ok` |
| `tools/tests/net_relay_tests.sh "<full filter>"` | exit 0: **813 total, 813 passed, 0 failed, 0 skipped** |
| of these | Coop 559 (6 new), Mod 146, Presence 77, guards 31; both relay tests (tcp, ws) passed |
| Worst frame in that run | **16,968 steps** of 18,000 (`MultiplayerModTests`); Coop 16,820, Presence 16,931, the new test 16,465 |

The test relay ran on 127.0.0.1 only and is stopped.

## Not verified

- No battle between two real games, and none over the real relay. The relay tests cover the lobby only.
- The words on who hosts came from the tests' made-up relay.
- The new test was run without the fix outside Unity only.
- Not run again: D2's probes, review 4's mixes of mode changes and of words in every frame, and the merges with the other lanes.
- Frame rates under 10 fps.

## Left behind

Probes and logs are in `/tmp/r5-coop.Je5zBl/` (`q.cs` is new; `p*.cs` are review 4's). The copies of the mod are deleted. The check tools left their usual logs
in the ignored `.scratch/`.
