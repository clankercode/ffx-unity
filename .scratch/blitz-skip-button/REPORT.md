ready f0aea7ea5

# B385 blitz-skip-button

**Cause.** `CutsceneSkip.CanStartInEngine` took "no control, nothing asked" for a cutscene and kept out map 62 alone.
The half-time card (212) has no control, no choice and no menu slot, so the button came up after 4 s and the chord
would have started a x16 skip. Live before the fix (developer save 24, blitz recipe):
`FAIL (Skip cutscene button shown in room 212 (event bl/bltz0201, control False))`.

**Fixes**
- e7a22bbe6: one named set, `CutsceneSkip.BlitzRooms` (every room whose event is `bltz*`: 62, 212, 340, 347, 352,
  355, 356, 359), read by the button, the chord and `StopReason.Blitzball`. New flags: `--blitz-skip-button`
  (the self-test holds 212 and 347 for 8 s and fails when the button shows) and `--skip-button-log` (the button's
  state once a second, a mouse of its own kept moving).
- c7f2f3141: developer guide.
- 7f2423e3a: the census found the same on the Bevelle conveyor (live: up 36 s, 30 of them with mini-game marker 9),
  so the skip also reads the native marker, `CutsceneSkip.MinigameLoop` (reasons 1, 5-10), given to the button and the chord by
  `SkipCutsceneButton.MinigameReason`; a running skip ends as `StopReason.Minigame`.
- f0aea7ea5: UI README.

**Tests that failed first.** `CutsceneSkipRoomTests` for 212, 340, 347, 352, 355, 356, 359 ("Expected False but was
True" at 4 s); 62 and the five Luca story scenes passed. The marker tests were written with their fix: their
before-evidence is the conveyor log.

**Census: can the button show?**

| Screen | Evidence | Before | After |
|---|---|---|---|
| Blitz match 62, half-time 212, team menus 347, tutorial 355 | live | yes (212) | no |
| Blitz 340, 352, 356, 359 | event name, test | yes | no |
| Luca story scenes (lchb08, lchb13, lchb06, lchb00) | test, live room 72 | yes | yes, kept |
| Bevelle conveyor 306 | live | yes, 36 s | no in the loop (30 s); still 7 s with control off outside it |
| Sin's icicles 324 | live | no (control on) | no |
| Jecht Shot (`swin0000` w32, `swin0200`) | script: raw-pad loop, no control call, choice or menu of its own | likely | no once marker 1 is on; not run live |
| NavMap hiku21 (382) | script: control off in w9 e6, pad read by script, no MsgChoice or MenuOpen | yes | yes: follow-up |
| Lightning, butterflies, cactuars, chocobo races, Gagazet ring, Macalania guards | script only: the loop workers toggle no control; not run live | undetermined | no while marked |
| Sphere grid, name entry, save screens, shops | menu slot or save state (`HasBlockingMenu`) | no | no |

**Live log after the fix.** 212: 15 logged seconds hidden; 347: 17 s hidden; 355: 21 s hidden; 62: hidden. The run
then ends at the self-test's 270 s limit in the second half (a whole match needs 1700 s, over the 300 s cap).

**Checks.** compile ok; EditMode `CutsceneSkip|SkipCutscene|SkipFmv|Blitz|Minigame` 195/195; full EditMode
(`PauseView.cs` touched) 4422: 4383 passed, 0 failed, 39 skipped, twice. A first full run failed
`AllocationsTests.ItCountsTheBodysOwnAllocations` (11 for 10); it passed alone twice and in both reruns. Privacy
check clean, five times.

**Left.** `.scratch/blitz-skip-button/`, 7.8 MB: live logs, result XML, scripts. x-left emptied.
