land

# mp-plugin-blitz, review 2

Reviewed: `a892e3a4f..489ac6c38` (code `14aeb1fac`). Reviewer model: claude-opus-5-6.

**0 blockers, 0 majors, 2 minors.** All 11 findings of review 1 are closed, and I found no regression in play. Both minors can wait for
mp-plugin-integrate: nothing loads the library yet.

Line numbers are in `lib/blitz.lua`. "Probe" means I ran it, outside Unity, against the lane's own library.

## Review 1's findings

| # | State | What I ran |
|---|---|---|
| M1 | Closed | 480 random team B decisions (132 left to the 20 s clock, 21 of those odd) judged by the desktop's own compiled code: none unread, none refused, and both games end with the same values. A whole match with a dribble also read there. |
| M2 | Closed | Release refused 1 or 7 times, with no match and in the phases that do not take the call: asked again each tick until taken, then no more. (While loading, the Go lets go instead.) |
| M3 | Closed | See "Steps". With `tick(true)` the worst Start loaded under every crowd I tried, up to 200 strangers and 60 messages of the opponent. |
| m1 | Closed | Six ways for a match to end, five crowd lengths: the bystander's next invite always opened the card. |
| m2 | Closed | An invite during `room.replaying`, or with `on_wire(..., true)`, opens nothing. A live one does. |
| m3 | Closed | Our End 3 closes the desktop's match both before and after the Go. |
| m4 | Closed | 300 random matches with delays and forfeits around full time: both cards agreed every time. The desktop's code picks the same winner in either order. |
| m5 | Closed | The accepter gives up at 20.0 s, the challenger at 22.0 s. |
| m6 | Closed | The match ended from inside each of the 10 events, six ways, by either player: no error, no hold left, nothing loaded after "closed". |
| m7 | Closed | 10,240 bytes packed is sent and played. 10,241 is called off, with nothing sent or loaded. |
| m8 | Closed | A Decide or End behind 5 to 110 hashes in one frame is read. A split in the newest hash is seen at once while at most 64 of our own wait. |

I also undid 16 pieces of these fixes one at a time. The lane's tests caught all 16.

## New findings

| # | Severity | Where | What happens |
|---|---|---|---|
| n1 | Minor | 968-971 | **`TICK_STEPS` (2,000) is not the most an ordinary tick takes.** Probe: up to 5,061 steps while `due()` says 0. |
| n2 | Minor | 845, 857 | **A game call that itself ends the match is not handled in two places.** |

**n1.** The lane's flood test never has our own hashes waiting or a 20 s default going out. Measured for one tick:

| Case | Steps |
|---|---|
| 20 s default goes out | 1,852 |
| The same, with invites from 14 strangers | 2,630 |
| The same, with 64 of our hashes waiting too | 4,513 |

This is harmless with `tick(true)` in its own handler, which has 20,000. It matters only if main.lua sets aside `TICK_STEPS` in a shared
handler. Fix: raise the constant to about 5,500 and add these cases to the test.

**n2.** Neither is likely, since it takes a game function that calls back into the library. Both were there before the fix round:

- `hold_tick` ends the match and answers true: `load_start` still runs, after "closed". The player's own save block would then be put
  away with nothing to bring it back. Fix: check `self.match == match` between the two calls. I tried this on a copy and all 390 tests passed.
- `make_start` ends the match and answers false: the library raises on a nil match, and the mod stops.

## Steps

| Case | Most steps | Limit |
|---|---|---|
| Worst 10 KiB Start, 128 of a crowd, 2 of the opponent, one handler | 16,309 | 18,000 |
| 6,100-byte Start, same crowd, one handler | 16,702 | 18,000 |
| `tick(true)`, worst Start, 128 of a crowd, 60 of the opponent | 15,892 | `due()`: 15,932 |

- These are from my own Unity run and match the report.
- `due()` was never too low: 16 streams of other shapes and sizes stayed at least 109 steps under it, the crowd cases at least 33.
- The 16,309 comes from the frame after the crowd stops. **With one handler, a single stranger talking in every frame keeps a 10 KiB Start
  waiting.** The report says so. mp-plugin-integrate must therefore use `tick(true)`.

## Notes for mp-plugin-integrate

- Hand `on_wire` no more than main.lua's 64 messages a frame. Each passed-over hash still costs about 47 steps, and 400 in one frame
  went over 20,000 and stopped the mod.
- With more than 64 of our own hashes waiting, a split shows with the next hash, about a second later.
- REPORT.md has about 1,550 words; RULES.md asks for 400 at most.

## Checks

| Check | Result |
|---|---|
| `git status --short` before and after | clean |
| Scope since review 1 | only `blitz.lua`, `MultiplayerBlitzTests.cs` and REPORT.md; the listed files and folders are untouched; `enabled = false` |
| `check-privacy.py` | clean |
| `tools/unity.sh check` | compile ok (through the editor; the quick compile was not available) |
| `check-test-filter.py`, base 8367fbdb4 | ok, selects the one changed class |
| EditMode with the vectors | 644 tests: 640 passed, 0 failed, 4 skipped |
| MultiplayerBlitzTests | 390 passed, 0 failed, 0 skipped |
| The same tests on review 1's library | 95 of 390 fail, as the report says |
| 30 random matches with delays and stalls | all 3-1 on both sides, no split, no hold left |
| Clean room, against 570 desktop files | clean: the same one 12-token run as before (the names `a` to `l`) |

The 4 skipped are MultiplayerMod (3) and MultiplayerPresence (1). They need the relay's binary or vectors.

## Not verified

- A real game, a real relay, or a live desktop player. M1, m3 and m4 used the desktop's pure code, not its game.
- The joined mod's step count, until main.lua loads the library.
- IL2CPP, and the native side (hash record, masks, variable table).
- The lane's 72 small breaks of the first round were not run again, by the lane or by me.

## Left behind

- `/tmp/blitz-r2`: probes (`src/probes.txt`, `src/MultiplayerBlitzTests.cs`), the desktop probe's sources, logs and outputs.
- `.scratch/unity-EditMode.CTSvdJhg.xml` and `.scratch/unity-CompileAll.log.pLaPwoYL`: this review's EditMode result and compile log.
