B385 ready 5e3d4c86e

# B385 blitz-skip-button

**Cause.** `CutsceneSkip.CanStartInEngine` took "no control, nothing asked" for a cutscene and kept out map 62 only.
Blitzball's half-time card (212) and the airship's NavMap (382) are exactly that. Live before the fix:
`FAIL (Skip cutscene button shown in room 212)`; NavMap: 10 logged seconds visible.

**Fixes**
- e7a22bbe6: one named set of `bltz*` rooms (62 to 359), read by the button, the chord and the stop reason.
- c7f2f3141, f0aea7ea5: guide, README.
- 7f2423e3a: the Bevelle conveyor showed the same, so the skip also reads the native mini-game marker.
- 169c8b429: the set is `CutsceneSkip.NoCutsceneRooms`, each room with its reason; the airship's menu room 382
  joins it as `StopReason.Menu`.
- 5e3d4c86e: ride and Jecht Shot tests.

**Failed first.** Seven blitz rooms and the NavMap (up at 4 s; a skip running into 382 ended as NameEntry).
Passed before: 62, the Luca scenes, the password screen. Set, bridge and Jecht Shot tests came with their fix.

**Census: can the button show?** (before, after; script rows not run live)

| Screen | Before | After |
|---|---|---|
| Blitz rooms (live 212; test the rest) | yes (212) | no |
| Luca scenes (test, live 72) | yes | kept |
| Conveyor 306 (live) | 36 s | no in loop; 7 s outside |
| Icicles 324 (live) | no | no |
| Jecht Shot (marker 1, test), other mini-games (script) | likely | no while marked |
| NavMap main page with B355's helper, destination list (382, live) | 10 s | no |
| NavMap password screen (live) | no, slot 0x4000 | no |
| NavMap search entry (not run) | likely | no, by room |
| Cid's talk 194, rides 374, 375 (test, live) | scenes | kept |
| Story destination lists in the rides (script) | likely | open: a room rule would end their scenes |
| Sphere grid, name entry, save, shops | no | no |

**Live log after.** Blitz 212/347/355: 15/17/21 s hidden. Airship, save 108, the helper check
(`--selftest-airship-helper=full`: NavMap, password screen, destination list): 20 logged seconds on 382, never
visible. List check (`--selftest-airship-lang`): 4 s, never visible. Both PASS.

**Checks.** compile ok; EditMode "CutsceneSkip|SkipCutscene|SkipFmv|Blitz|Minigame|Airship|NavMap" 223/223 (red
first: 22 of 24); full EditMode 4383/0/39 twice, before the airship change; privacy clean; x-left emptied.

**Left.** `.scratch/blitz-skip-button/`, 8.1 MB.
