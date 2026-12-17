ready 81670e4c4

# B497 free-cam-keys report

## What changed

- **F, "Free camera"** (rebindable, FfxuKeys): toggles Free through the operations menu's camera row. It needs
  HasInput and does nothing while a text field has focus. **P, "Pause game"** (rebindable): pauses and resumes, but
  only while Free is drawn.
- **Owner's rule (2026-12-17)**, implemented in `Runtime/Cameras/FreeCamPause.cs` behind `IFreeCamPauseHost`
  (GameHost implements it):
  - In the field, F (or the menu) turning Free on pauses the game, the same as P. In a battle, F leaves the game
    running. P pauses and resumes while Free is on, in both.
  - F turning Free off lets go of Free's own pause only. If P let the game run on, F off asks nothing.
  - Other holds (the Esc menu, a minimized window) are never touched.
- **FreeCamToast**: a persistent toast shows the key as a key cap (zero-allocation, rebuilt on FfxuKeys.Version):
  - "Paused" while Free holds the game.
  - "Battle free camera controls on: [F] to turn off" in a battle.
  - The Free help line names F and P.
- **Battle free camera**: the "Battle free camera" option sits next to "Battle camera controls". It works only while
  the controls are on (`BattleFreeAvailable`).
  - F toggles the controls, starting from the battle's pose and using the same Free code.
  - While the controls are on, input is withheld (GameInput.HoldAll, the BattleInputTaken PickBodies guard).
  - With the controls off, the camera stays and the bar shows "free". A pick, Auto or the step key returns to the
    game's cameras.
  - The battle ending, a game over or leaving the battle drops the free camera.
  - With the option off, F does nothing and there is no per-frame cost. The cull bypass applies, and KoFraming
    stands aside.
- **Self-tests**:
  - `--selftest-ops-cameras=quick` adds F/P stages:
    - Paused right after F in the field.
    - rule (a): field F on, then F off, holds and then releases (exactly one more ask).
    - rule (b): field F, P, F leaves the game running and F off asks nothing.
    - `--camera-shots=DIR` saves `field-free-paused-<look>.png`.
  - `--selftest-battle-free-camera` checks rule (c): neither battle F on nor F off asks the game anything. It also
    checks the start pose, input withheld, controls off with the UI working, P, the drop on leaving, and the shots.
- **Docs**: docs/dev-tools.md, BattleCameras.md, the Settings descriptions and the FfxuKeys/FreeCamToast comments.

## Tests

- EditMode, filtered (the lane's filter: OpsCameras|CameraModes|CameraMath|FreeCamera|BattleCamera|FfxuKeys|GameInput|
  LookToast|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|FreeCameraKeys|
  OptionsPanelDescriptions): **147/147** after the FreeCamPause seam and the ffxu-dev merge (81670e4c4); 142/142 before.
  New for the F-off rule (FreeCameraKeysTests, fake host recording every HoldPause call):
  FieldFOnThenFOffHoldsThenLetsGo (a), FieldFOnPFOffStaysRunningAndReleasesOnce (b), BattleFOnFOffNeverHoldsTheGame (c),
  BattlePPausesAndFOffLetsThatGo, AnotherOwnersHoldOutlivesFOff.
- EditMode, full suite (once, Ui.cs and GameHost are shared): 5801 passed, 0 failed, 3 inconclusive, 41 skipped. The 3
  inconclusives are the real-data isolation guard: a live player I don't own (PID 1664712) wrote to the real data folder.
- Native after the merge (devboot change from ffxu-dev): `native.sh build linux` + `install-unity linux` OK.
- Live, x-boss hidden, build 81670e4c4:
  - `--selftest-ops-cameras=quick --devsave=7`: PASS. F held the game and showed the paused toast; P ran / P held;
    "rule (a) field: F on held the game, F off let it go (one release: asks 3 to 4)"; "rule (b) field: F, P, F: the game
    was running and stays running, F off asked nothing (asks 6 to 6)". Picture field-free-paused-remastered.png: the
    "[P] Game paused: P lets it run on" toast right after F.
  - `--selftest-battle-free-camera --devsave=7 --battle=6,0,0`: PASS. "rule (c) battle: F on asked the game nothing
    (asks 0 to 0), not paused"; start pose 0.00 units away; W moved 61 units; P paused (update 210 to 210) and resumed;
    "rule (c) battle: F off asked the game nothing (asks 2 to 2), the battle runs"; menu opened, Auto went back.
    Pictures looked at: the toast "[F] Battle free camera controls on: F to turn off", controls off with the bar
    "Camera · free" and no toast, the menu working.
- Cost (x-left): `--free-camera-cost=6`, headless, main-thread work per frame (not the
  frame gap): option off 8.066 ms mean / p95 15.1 / p99 30.2; on (controls off, camera free) 7.192 / 13.5 / 36.3;
  off again 5.443 / 7.2 / 7.9. The self-test's on − mean(off) is +0.44 ms, but the two option-off windows differ
  by 2.6 ms, so the cost is lost in the battle's own noise; no hot path was added (option off: one bool read).

## Follow-ups

- The battle free camera needs "Battle camera controls" on (it lives in that bar); the option is greyed without it.
  If the owner wants it standalone, the bar's "free" state needs a home outside the bar.
- P in a battle also works while the controls are off (camera kept, bar "free"): Free is still drawn, so P pauses and
  resumes there too. The self-test drives P only with the controls on; the controls-off case is covered by the code
  path (PauseKeyCounts(Drawn)), not by a live step.
- Classic-look pictures not taken (Remastered only); the toasts are the same Ui toast in both looks.
