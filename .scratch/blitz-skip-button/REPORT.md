ready 169c8b429

# B385 blitz-skip-button

**Cause.** `CutsceneSkip.CanStartInEngine` took "no control, nothing asked" for a cutscene and kept out map 62 only.
Blitzball's half-time card (212) and the airship's NavMap (382) are exactly that. Live before the fix:
`FAIL (Skip cutscene button shown in room 212)`; NavMap: 10 logged seconds visible.

**Fixes**
- e7a22bbe6: one named set of `bltz*` rooms (62, 212, 340, 347, 352, 355, 356, 359), read by the button, the chord
  and the stop reason.
- c7f2f3141: developer guide.
- 7f2423e3a: the Bevelle conveyor showed the same (live: 36 s), so the skip also reads the native mini-game marker.
- f0aea7ea5: UI README.
- 169c8b429: the set is `CutsceneSkip.NoCutsceneRooms`, each room with its reason; the airship's menu room 382
  joins it as `StopReason.Menu`.

**Failed first.** Seven blitz rooms and the NavMap (up at 4 s; a skip running into 382 ended as NameEntry).
Passed before: 62, the Luca scenes, the password screen. Marker, set and bridge tests came with their fix.

**Census: can the button show?** (before, after)

| Screen | Before | After |
|---|---|---|
| Blitz rooms (live 212, 347, 355; test the rest) | yes (212 live) | no |
| Luca story scenes (test, live room 72) | yes | yes, kept |
| Bevelle conveyor 306 (live) | yes, 36 s | no in loop; 7 s outside |
| Sin's icicles 324 (live) | no, control on | no |
| Jecht Shot, other mini-games (script only) | likely, undetermined | no while marked |
| NavMap main page with B355's helper, destination list (382, live) | yes, 10 s | no |
| NavMap password screen (382, live) | no, slot 0x4000 | no |
| NavMap search entry (382, not run) | likely | no, by room |
| Cid's talk, bridge 194 (script, test) | yes, a scene | yes, kept |
| Sphere grid, name entry, save, shops | no | no |

**Live log after.** Blitz 212: 15 s hidden; 347: 17 s; 355: 21 s. Airship, save 108, the helper mod's own check
(`--selftest-airship-helper=full`: NavMap, password screen, destination list): 20 logged seconds on 382, never
visible. The list check (`--selftest-airship-lang`): 4 s, never visible. Both PASS.

**Checks.** compile ok; filtered EditMode 199/199 (red first: 22 of 24); full EditMode 4383/0/39 twice, before the
airship change; privacy clean; x-left emptied.

**Left.** `.scratch/blitz-skip-button/`, 8.1 MB: logs, XML, scripts.
