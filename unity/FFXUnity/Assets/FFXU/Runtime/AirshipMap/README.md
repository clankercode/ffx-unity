# Airship world map (B463)

The 3D overworld destination-selection screen that replaces the airship NavMap list (map 382).
Method and split of work: see the lane's METHOD.md / REPORT.md in the ticket log.

- `AirshipMapCore.cs` — pure mechanics (places, world heightfield, label state/fade/scale/overlap,
  directional picking) and the style seam (`AirshipMapLook`, `IAirshipMapTerrain/Pins/Routes`).
- `AirshipMapData.cs` — the game seam: places/names/mask at run time, Spira's shape sampled from the
  world-map meshes the game draws under map 382 (never stored), procedural fallback when the read fails.
  Each place stands where the game puts its list-route arrow for the row (`PlaceAnchor`); only a bit
  without one falls back to its Search trigger's centre or a stand-in.
- `AirshipMapScene.cs` — the greybox stage (own layer 29, own URP base camera) and greybox geometry.
- `AirshipMapView.cs` — the host view: screen-space labels, camera, pad/keys/mouse input.
- `AirshipMapSelfTest.cs` — `--selftest-airship-map` (stills in `--airship-map-shots=DIR`;
  `--airship-map-offline` opens the synthetic world; `--airship-map-preview` opens the view alone;
  `--airship-map-warp=MAP[,ENT]` jumps first, e.g. 382 so the live terrain read sees Spira;
  `--airship-map-probe` logs every stage part: readable, enabled, vertex count, world bounds;
  `--airship-map-cost=S` times the screen closed against open, S seconds each: main-thread work less
  its waits, render thread, GPU, mean/p95/p99; `--airship-map-unlock-all` finds all 9 discoverable
  places in this run's memory first, with the airship helper's cheat call, nothing saved;
  `--airship-map-mask=0xNNN` instead leaves exactly those discoverable places found (the developer-only
  clear, then the unlock), so developer save 108 also gives the some-found still;
  `--airship-map-clip=S` keeps S seconds of 60 fps frames in `<shots>/clip/` (the runtime's shared
  `FrameClip`; its `frames.csv` says whether to flip) while the active place steps each second).
- `AirshipMapDestinations.cs` — the game's 26 list ids (1..26 but 12): landing map, region, the
  discoverable bit of each (the two password rows share map 21 and have a bit each), and where the
  list-route arrow stands for each row (`ArrowAnchor`, from the script's worker 9).
- `AirshipMapLockStep.cs` / `AirshipMapBoardFlow.cs` — the pure seams: how the game's cursor gets to a
  destination, and the board's phases (Off, Board, Driving, GameAsks). A pick is one selection in the
  game's list (`Runtime/GameMenuJump.cs`, `ffxu_game_menu_select`, lane menu-instant-select): the cursor
  on the row and the Confirm in one of the game's updates, with no direction key and no cursor sound, so
  the question is up at once. Only when that cannot be done (an older native library, a row not known
  yet, the game refused) does the board tap its way there as before, a key a row. The game's Yes/No
  question reuses the list's cursor variables (row 0..1 of last row 1), and its read changes a few
  frames before layer 29 shows: the lock-step only learns from and acts on reads of the list's own
  length, and after the question the board comes back only on the list's own read. Taps go at the
  input's pace: no Up/Down is asked for while one is still queued, held or in its release gap
  (`BoardFacts.KeysFree`), so no tap is refused and no retap wait starts. A drive ends only when the
  cursor stops moving for `DriveStallSeconds` (3 s) or moves more rows than down and back up the
  list, never on a fixed time, so a long list on a slow game is still driven to its row.
- `AirshipMapBoardHost.cs` — `--airship-map-board`: on map 382 it shows the board while the game's
  list (layers 10-12) is up, holds the game's input (`GameHost.Capture`), claims Esc, and taps the
  game's list to the picked row; the game's own Yes/No (layer 29) stays the game's. The NavMap read
  (`NavMapReader`, by default `ReadGame`) is B400's one native read, `FfxGame.CompletionNavMap`
  (`ffxu_completion_navmap`), parsed by `NavMapRead.Parse`; no game, a shut NavMap or an older library
  read inactive, and then the board never shows and the game's list is untouched.
  Lane B463b: until the lock-step knows every row it also reads the game's whole list at once
  (`NavMapListReader`, `ffxu_completion_navmap_list`: v18[0..=v16]) and `NavMapLockStep.Teach`es it,
  so a pick goes straight to its row and a place the save's list lacks is refused with no tap. An
  older library answers 0 rows and the lock-step learns row by row as before.
  With `--selftest-airship-map --airship-map-board --airship-map-lockstep --airship-map-warp=382`
  the self-test opens the game's list, picks each found place on the board and checks the game asks
  about that destination (each question answered No, so nothing travels).
- `AirshipMapScreen.cs` — the board screen seam (lane B463b): `IAirshipMapScreen`, which
  `AirshipMapView` is, and `AirshipMapScreens.Factory`, where the design lane gives another screen.
  `SelectPlace` is a mod's selection (`ffxu.game_menu`, API 67) made on our screen's own cursor.
  While the board's flow is not Off the host holds the game's own screen hidden through the core's
  seams: the 2D overlay (`MapLayers.SetUiOverlayHidden`; in GameAsks all but layer 29) and the HELP
  line (`MessageView.HideMessageWindow`, window 1). Both are owner-held: several owners, each releases
  its own.
- `AirshipMapArrowProbe.cs` — with `--airship-map-probe` on map 382 it logs the room's actors once
  and the game's red route arrow (`f176`) each time it settles, to measure where each list row points.

Spira's terrain is read only while the shown room is the NavMap (382); anywhere else the procedural
fallback is used, so another room's meshes can never be taken for the world map.

The game's script keeps running underneath: the board view (step 3, `NavMapBoard`/lock-step) sets the
game's own list cursor and gives the script the Confirm it waits for (or, as the fallback, the same
scan-code taps the list already takes), so the game always gets the selection its own list would give.
The live self-tests hold every pick to that (`AirshipCursorSteps.cs`): the row the game's question is
about, 0 direction keys, and at most the one cursor sound the question itself makes as it opens.

Every visual choice beyond the greybox belongs to the design lane (`Runtime/AirshipMap/Look/`),
which supplies its own `AirshipMapLook` without touching the core files above.

## Look/: the airship screen over the game's own map (lane B463b round 2)

The game's 3D world map (room 382) stays on screen; every overlay piece is FFXU's, drawn in UI Toolkit
through the board seam (`AirshipMapScreens.Factory`). Settings › Interface › "Airship map" picks the
screen: The game's (its own list, untouched), Glass (the default) or Minimal.

- `AirshipUiBoardScreen.cs` — the `IAirshipMapScreen` the board opens: our screen in the chosen look,
  hands the board the row the player flies to, holds still while the board drives the game's cursor,
  lets a refused pick go, and switches look with a cross-fade (V, the pad's top button Y/△, or the
  chip top right; kept in the setting unless `--airship-ui=` pinned the look).
- `AirshipUiScreen.cs`, `AirshipUiTakes.cs`, `AirshipUiExtras.cs` — the screen: the list, the place
  plates on the map, the readout, recent places (keys 1-5 / numpad 1-5 or a click), the airship tag,
  the look chip. Mouse, keys and pad move one cursor (`AirshipUiCursor.cs`). A hidden screen stays
  built but does no work per frame.
- `AirshipUiCameraHop.cs` — the view hops and turns to the place under the cursor (critically damped
  springs on the drawn camera, off the NavMap room nothing is put on); a hover holds it still.
  `--airship-ui-camera=off` keeps the game's own view.
  The globe turns at half the game's speed while the screen is open (`OrbitSpeedScale`, lane B586). The
  mouse moving over the open map (not the panels) eases it to a tenth of that (`AirshipOrbitPace`, lane
  B615). It stays slow while the pointer rests on a place and for 10 s after the last move
  (`HoldSeconds`), then eases back over about 3 s. Once the keys or the pad move the cursor, a resting
  pointer no longer renews the hold. Only the speed changes, never the angle, so the view cannot jump.
- `AirshipUiPrefs.cs` — `airship-ui.json` in FFXU's data folder (beside settings.json), never in the
  game's save: `{"version":1,"recent":[dest,...]}`, newest first, at most 5. A pick becomes a flight
  only when the game asked about it (its question on screen), the list went, and the game left the
  map (`AirshipUiFlightWatch`); No, a refusal or staying on the map records nothing.
- `AirshipUiArt.cs`, `LookEase.cs`, `AirshipUiShip.cs`, `AirshipUiModel.cs` — gradients, fonts (with
  the UI's CJK faces behind them), easing, the airship tag, the rows and marked places.

How to run (players via `tools/xleft.sh run --headless --fresh --mute --devsave=108 --assume-focus`):

- `--airship-map-board --airship-ui=glass|readout` plays with our screen in that look (Readout is
  "Minimal"); the pin never saves.
- `--selftest-airship-ui [--airship-ui-shots=DIR] [--airship-ui-takes=glass,readout] [--airship-ui-clip=S]
  [--airship-ui-cost=S]` — stepped stills (game, bare map, idle/hover/selected per look), the names
  fit, a 60 fps clip (S seconds, default 6); with `--airship-ui-cost=S` it measures S seconds per
  look instead (main work minus waits, render thread, GPU).
- `--selftest-airship-ui-board --airship-map-board --airship-ui=<look> [--airship-ui-shots=DIR]` —
  the live board: rows = the game's list, key and pointer picks to the game's own question, Back,
  recents, the airship, the look switch both ways, the globe's speed before, under and after the
  pointer (`orbit ...` lines), and a hidden screen that places nothing.
- EditMode: `tools/unity.sh test EditMode 'AirshipUi|AirshipLook|AirshipGlassMouse|AirshipHoverSlow'`.
