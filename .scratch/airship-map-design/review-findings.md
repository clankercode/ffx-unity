fix first
reviewed head 8c5b9c753e7ac47f32f5eb771a79abec4faef4e2

Paths under `unity/FFXUnity/Assets/FFXU/Runtime/AirshipMap/Look/` unless said. Uncommitted edits that appeared meanwhile start on 1 and 2 (not reviewed).

## Findings

**important**

1. `AirshipUiExtras.cs:90` `_reticle?.BringToFront();` has no `order:` reason. `UiOrderTests.NoRuntimeCodeMovesALayerUnconditionally` (`Tests/EditMode/UiOrderTests.cs:256`) scans all of `Runtime` and fails on it; the lane's filters (`test-wire.log`, `test-seam4.log`) never ran `UiOrderTests`. Scenario: the lead's post-land run goes red.
2. `--selftest-airship-ui` fails at HEAD, both sizes (`runs/ui5/selftest-*.txt`: "glass: the click chose row -1, not 9"). `AirshipUiSelfTest.cs:172-181` takes the click point 63 frames early, and the camera hop glides the view meanwhile (Mi'ihen's mark: (1060,900), then (1075,948)). REPORT.md cites ui5 without its FAIL.

**follow-up**

3. A hover does not hold the view, though the comment at `AirshipUiScreen.cs:534-538` promises it: `AimView` releases the hop only when a choice drops, and a resting pointer re-hovers nothing. Hover a mark right after open: the row stays lit, the mark slides off, the click hits empty sea.
4. The hop thins the marks: ui5's idle log puts Besaid Falls at y=1178 of 1080 (hidden); board7 made 1 of 3 possible picks on a mark, board6 before the hop 3 of 3.
5. `AirshipUiScreen.cs:514-521`: a hidden screen still runs `PlaceOnMap` and `Pose` every frame the game's camera moves (only `UpdateShip` checks `Shown`). After one flight, walking Besaid costs about 30 `WorldToViewportPoint` calls and 150 style writes a frame; the cost run never measures built-and-hidden. Return when `!Shown && _shown.Settled(now)`.
6. `AirshipUiArt.cs:40-54`: no `fallbackFontAssetTable` (`Ui.LoadCjkFonts` gives the other UI fonts one). Place names are the game's localized text, so on a jp/kr/ch install the four marked places draw blank in list, plates and readout.
7. `AirshipUiBoardScreen.cs:231-235` un-chooses only on a Driving edge it saw: a pick refused in the host's first Driving tick stays chosen, Up/Down dead until Back. Unreachable today; no test covers the un-choose (the board self-test fails on any refusal).
8. Untested: the unpinned look switch (`SwitchTake`, `AirshipMapChoice.Set`, `Changed`), "The game's list" leaving the screen alone, `--airship-ui` never saving (the self-test runs pinned). No allocation window; `Poses` is printed, not gated.
9. Nothing in `docs/` or `Runtime/AirshipMap/README.md` on `airship-ui.json`, the switch keys, `--airship-ui=`, `--selftest-airship-ui(-board)`, `--airship-ui-camera=off`.

**nit**

10. Round-1 leftovers: `LookColour` (`LookEase.cs:82-104`, one test), `UiArt.Diamond`, `UiArt.Mix`, `Mark.Lamp` (`AirshipUiScreen.cs:107`), `ShipPlateRect`, `ChipRect` (`AirshipUiExtras.cs:871,876`), `AirshipUiCameraHop.Amount`; `tools/privacy-allow.txt:4-5` still allows the gone IM FELL address (removal staged, uncommitted).
11. Both self-tests start their own coroutine (`AirshipUiBoardSelfTest.cs:52`, `AirshipUiSelfTest.cs:44`) where RULES say `SelfTestSteps.Start`; later waits have no overall bound.
12. `SwitchTake` calls `SnapToCursor`, which clears `_pickAnchored`: after a pointer pick on the map, V glides the held place to the screen's middle.
13. `AirshipUiFlightWatch.Step` arms on any GameAsks-to-Off, "the game did not ask after Confirm" too: leaving the map within 90 s records a flight that never happened.

## Checked, fine

- One cursor: keys, pad, wheel, hover and click all move `AirshipUiCursor`; nothing moves it while chosen; a click on the chosen row flies.
- Lock: `Locked` for Driving; steps, hovers, clicks and confirms refused; Back leaves through `CancelRequested`.
- Nothing reaches the game unowned: `OnFlown` and `OnBackedOut` check `_open`; the link subscribes only while owned; `Choose` refuses outside Board.
- Look switch: `_take`, shown screen and setting stay in step by reading.
- Recents: only asked-then-left records; No and a refusal do not; temp file, fsync, `File.Replace`; self-tests and EditMode never write the player's folder.
- Lifetimes: `Changed` unsubscribed, factory restored, `PanelSettings` and both screens destroyed; the hop never accumulates and rests off room 382.
- Per-frame: no allocation found in Update, LateUpdate, Pose or the painters.
- C# 9, IL2CPP-safe; `SelfTestExit.Quit` and `SelfTestInput.TapIfIdle` used; board7 glass and readout PASS at HEAD.
