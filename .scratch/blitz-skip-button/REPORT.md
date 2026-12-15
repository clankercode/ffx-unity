ready f0aea7ea5

# B385 blitz-skip-button

**Cause.** `CutsceneSkip.CanStartInEngine` took "no control, nothing asked" for a cutscene and kept out map 62 only.
The half-time card (212) is exactly that, so the button came up after 4 s. Live before the fix (save 24): `FAIL (Skip
cutscene button shown in room 212)`.

**Fixes**
- e7a22bbe6: one named set, `CutsceneSkip.BlitzRooms` (every `bltz*` room: 62, 212, 340, 347, 352, 355, 356, 359),
  read by the button, the chord and `StopReason.Blitzball`. Flags: `--blitz-skip-button`, `--skip-button-log`.
- c7f2f3141: developer guide.
- 7f2423e3a: the census found the same on the Bevelle conveyor (live: up 36 s, 30 with mini-game marker 9), so the
  skip also reads the native marker (`CutsceneSkip.MinigameLoop`) and ends as `StopReason.Minigame`.
- f0aea7ea5: UI README.

**Failed first.** `CutsceneSkipRoomTests` for 212, 340, 347, 352, 355, 356, 359 (button up at 4 s); 62 and five
Luca story scenes passed. The marker tests came with their fix.

**Census: can the button show?**

| Screen | Evidence | Before | After |
|---|---|---|---|
| Blitz 62, 212, 347, 355 | live | yes (212) | no |
| Blitz 340, 352, 356, 359 | event name, test | yes | no |
| Luca story scenes | test, live room 72 | yes | yes, kept |
| Bevelle conveyor 306 | live | yes, 36 s | no in the loop; 7 s with control off outside it |
| Sin's icicles 324 | live | no (control on) | no |
| Jecht Shot | script only (raw-pad loop) | likely | no while marker 1 is on; not run live |
| NavMap hiku21 (382) | script only (control off, no choice) | yes | yes, follow-up |
| Lightning, butterflies, cactuars, chocobo races, Gagazet ring, Macalania guards | script only | undetermined | no while marked |
| Sphere grid, name entry, save, shops | menu slot or save state | no | no |

**Live log after.** 212: 15 s hidden; 347: 17 s hidden; 355: 21 s; 62: hidden. The run ends at the self-test's
270 s limit in the second half (a whole match needs 1700 s).

**Checks.** compile ok; filtered EditMode 195/195; full EditMode (`PauseView.cs` touched) 4422: 4383 passed,
0 failed, 39 skipped, twice; one first-run `AllocationsTests` failure (11 for 10) passed alone twice; privacy clean.

**Left.** `.scratch/blitz-skip-button/`, 7.8 MB: logs, result XML, scripts. x-left emptied.
