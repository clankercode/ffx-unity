ready 522331d8b

**List.** `UserSettings.Speeds` is 0.25, 0.5, 1, 1.5, 2, 3, 4, 8, 12, 16; every reader is made from it: `SpeedIndex` (a saved speed loads to the nearest entry), `StepSpeed`, labels, notices, the Settings row, `PauseView`, `ModRuntime.RequestSpeed`, `MovieView`, `TextureVideo`, `RagdollTiming`, `StateOverlay`. No other copy remains. `CutsceneSkip.SkipSpeed` stays ×8 (tested).

**Native.** Carried patch `ffx-host-clock-speed-16.patch` (host clock `SPEEDS` to 16); `stretch.rs` `RATES` follow. At ×12/×16: frame limiter 1 ms sleep, as from ×8 up; a movie plays at ×2 (`media.rs` cap), the request kept; `MovieView` and `TextureVideo` take the list's top; the update cursor cuts as at ×8; an update runs at most 9 ticks; ragdolls: 48 steps (0.8 s of game time) a call, enough while an update takes under 50 ms.

**Limit at ×16: the game thread.** A tick costs 7-8 ms in bsil00 on x-left: ×8 and ×16 both stop near ×4.1-4.4 on a quiet box (×3.6 loaded). ×16 needs 2 ms a tick and over 9 ticks an update below 53 updates a second.

**Buttons.** Reusable `PcMenuChoiceRow` (Game speed is its first use): ten buttons, the chosen one highlighted, a click is the panel's ClickEvent as on the page's other rows; Left/Right, wheel and confirm step.

**Tests.** `tools/native.sh clippy`, `test linux` (core 627/0), `build linux`, `install-unity`: ok. `tools/unity.sh check`: ok. `tools/unity.sh test EditMode "PcSettings|Options|Speed|CutsceneSkip|Modding"`: 247/0; `UssStyleSheet`: 2/2. Without the change: 6 of 9 list, skip and row tests fail; both new native tests fail.

**Live** (x-left, devsave 7, sound on). `--selftest-ux` PASS at 1280×720 and 1024×768: the click step picks ×1.5; the layout checks show one line beside the name at 75% and 100%, two at 125%, every label in its button. `--selftest-speed` PASS: ×1 30.2, ×3 90.0 (3.00×), ×16 107.9 ticks a second (3.60×: 9 ticks an update, no limiter sleep). `sweep 7 15 27`: 3 exact. Feeder: 0 blocks skipped at ×1, ×3, ×16; no audio error line. Both boxes cleaned.

**Not shown.** A real mouse (the self-test sends the ClickEvent). Texture video at ×16, cutscenes at ×12/×16, battle at ×16: not run.

**Lua.** Nothing new: the row is engine UI; `ffxu.request.speed` takes the new list.

**Owner check:** try in build 173: Settings › Game: the ten speed buttons by mouse and with `[` `]`; ×3 and ×16 in the field.

**Left in `.scratch/speed-16x/`:** this report, STATE.md, scripts, `logs/`, and `.scratch/xleft/` (cited player logs; 40 reviewer pictures, unread by me).
