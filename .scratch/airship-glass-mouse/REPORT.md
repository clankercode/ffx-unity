ready d2774c5f2

# B586 airship-glass-mouse report

## Built

1. **Wheel scroll + pointer highlight** (`AirshipUiCursor.cs`, `AirshipUiScreen.cs`): `Wheel(notches)` now scrolls only `Top` (clamped to `[0, Count - Visible]`) without moving `Index`. When the pointer is over the list, `AirshipUiScreen.Wheel` highlights the row now under the pointer using logical `Cursor.Top * _rowH` so tiny mouse movements mid-ease never snap back.
2. **Cursor sound** (`AirshipUiSound.cs`, `AirshipUiScreen.cs`, `AirshipUiBoardScreen.cs`): Decodes the game's menu cursor sound (SE 1, `SndPlayClick(1)`) once per session on a background worker via `FfxGame.ClassicSounds`/`ClassicSound` (`48000 Hz, 1 ch, 278 ms`). `AirshipUiCursorSoundGate` plays once per distinct row change, at most once per frame, with `MinInterval = 0.045s` (prevents bursts on fast wheel spins/sweeps while 85 ms held-key repeats tick like normal menus; `AirshipMapBoardHost`'s synthetic walk stays `quiet: true`).
3. **Clearer marks, hover name tags, rotating labels** (`AirshipUiTakes.cs`, `AirshipUiScreen.cs`, `AirshipUiModel.cs`, `AirshipUiLabelPlanner.cs`, `AirshipUiExtras.cs`): Every unique-UV destination in Glass and Minimal now has a dark halo, contrasting outer ring, inner diamond and interactive name tag. Hovering any mark highlights its row and gives its tag priority 0. `AirshipUiLabelPlanner` places every non-overlapping tag (14 poses via `TryChooseClear`) clear of screen edges, take panels, live plugin windows (`ModWindows`), toasts, bug report, ship and marks. Crowded clusters rotate fairly every 4.5 s (blocked-last-epoch first; isolated labels stay steady), with incoming labels waiting for conflicting outgoing labels to fade below 0.02 opacity so two visible tags never overlap even mid-fade.
4. **Shared HUD sort order & click blocking** (`PanelSortOrder.cs`, `AirshipUiScreen.cs`, all 13 runtime `PanelSettings` sites): Single shared `PanelSortOrder` table puts `AirshipScreen` (4) below `ModPanels` (5), `GameUi` (10: `ModWindows`, Completionist card, toasts, Esc menu, bug report) and FPS/dev HUDs (40+). `HandleMouseInput` yields hover/click/back/wheel whenever a higher panel hits under the pointer.
5. **50% world-map rotation** (`AirshipUiCameraHop.cs`): All four owner snapshots showed idle browsing with camera yaw circling `(40, *, -40)` at `0.25°/update`. `AirshipHopMath.StepSlowOrbit` slows this idle orbit to 50% (`OrbitSpeedScale = 0.5f`) while Glass/Minimal is open, keeping hop springs (`TravelOmega`, `CloseOmega`, `SpinOmega`, `LiftOmega`) and "The game's" look unchanged.

Work stayed in C# because it owns the UI Toolkit `Painter2D` marks, `PanelSettings` sort order and 3D camera projection/hop math.

## Verification

- `python3 -I tools/check-test-filter.py "AirshipUi|AirshipMap|AirshipLook|AirshipFixes|AirshipGlassMouse|AirshipHelper|CompletionistB572|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`: ok (2/2 touched classes selected).
- `tools/unity.sh test EditMode "<filter>"`: 246/246 passed, 0 failed.
- `tools/unity.sh test EditMode` (full suite for 1-line `Ui.cs` change): 7164 passed, 53 skipped; 2 unrelated GC/alloc flakes (`Api21CardSectionCapAndUnresolvedNameRetryAndZeroAllocVersionPoll`, `TasksGoWithTheirModOverAHundredReloads`) passed 2/2 on rerun.
- `tools/unity.sh build linux64`: Succeeded (0 errors).
- `tools/xleft.sh --host x-left run ... --devsave=108 --mute --assume-focus --selftest-airship-ui --airship-ui-shots=shots --airship-ui-clip=6`: PASS (`glass` 16 labels, `readout` 21 labels, `wheel Top 0->3, highlight 3->6, sounds=3`, both 360-frame 60 fps clips 0 skipped; GPU others 0.8% avg, CPU 39% avg).
- `tools/xleft.sh --host x-left run --headless ... --selftest-airship-ui --airship-ui-clip=0`: PASS (`loaded cursor sound SE 1 (48000 Hz, 1 ch, 278 ms)`, `clipReady=True` both looks).
- `tools/xleft.sh --host x-left run ... --devsave=108 --mute --assume-focus --mods --airship-map-board --airship-ui=glass --selftest-airship-ui-board --airship-ui-shots=board-shots`: PASS (24 rows, 6/6 picks, Completionist & Al Bhed Primers plugin windows cleanly above Airship UI with zero label overlap).
- `tools/xleft.sh --host x-left sweep 7 15 27`: 3/3 PASS (mean RGB diff 9.366 / 6.897 / 6.681; all within 12/255).
- `python3 -I tools/check-privacy.py`: clean. `git merge ffxu-dev`: Already up to date. Both boxes cleaned (`clean --all`).

## Pictures and clips (kept in `.scratch/airship-glass-mouse/`)

- `.scratch/airship-glass-mouse/shots/glass-idle-1861x1024.png`
- `.scratch/airship-glass-mouse/shots/glass-hover-story-1861x1024.png`
- `.scratch/airship-glass-mouse/shots/glass-wheel-1861x1024.png`
- `.scratch/airship-glass-mouse/shots/glass-hover-1861x1024.png`
- `.scratch/airship-glass-mouse/shots/glass-selected-1861x1024.png`
- `.scratch/airship-glass-mouse/shots/readout-idle-1861x1024.png`
- `.scratch/airship-glass-mouse/shots/readout-hover-story-1861x1024.png`
- `.scratch/airship-glass-mouse/shots/readout-wheel-1861x1024.png`
- `.scratch/airship-glass-mouse/shots/readout-hover-1861x1024.png`
- `.scratch/airship-glass-mouse/shots/readout-selected-1861x1024.png`
- `.scratch/airship-glass-mouse/shots/glass-board-open-1861x1024.png`
- `.scratch/airship-glass-mouse/shots/glass-board-hover-1861x1024.png`
- `.scratch/airship-glass-mouse/shots/glass-board-chosen-1861x1024.png`
- `.scratch/airship-glass-mouse/shots/readout-board-switched-1861x1024.png`
- `.scratch/airship-glass-mouse/glass-wheel-hover-60fps.mp4`
- `.scratch/airship-glass-mouse/readout-wheel-hover-60fps.mp4`

Leftovers in `.scratch/`: only `.scratch/airship-glass-mouse/` (PROMPT.md, REPORT.md, cited stills and 60 fps clips); all temporary logs, sweep output and remote run folders removed. Known issues: none.
