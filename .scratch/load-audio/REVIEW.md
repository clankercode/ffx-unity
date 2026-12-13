land
reviewed head f2c971fe7

# Independent review of B279 load-audio

Reviewed `lane/load-audio` (`3571001a6`, then merged `ffxu-dev` `a2299de1b` cleanly at `f2c971fe7`; diff `ffxu-dev...HEAD` touches 13 files: `AudioPause.cs`, `StateView3D.cs`, `FoliageRuntime.cs`, `RoomLoadHold.cs`, `LoadCover.cs`, `LoadingScreen.cs`, `ResultsLoadFlashTest.cs`, `AudioPauseTests.cs`, `LoadAnywhereTests.cs`, `LoadHoldTests.cs`, `docs/dev-tools.md`, `Foliage/README.md`).

## Findings

### 1. The rule (exhaustive Runtime/ audit)
Every audio pause, duck, and volume/fade site in `unity/FFXUnity/Assets/FFXU/Runtime/` was grepped and checked against the rule (only Esc menu, "Pause while minimized", and the game's own actions may pause or duck sound):
- **`AudioPause.Hold` -> `AudioListener.pause` + `FfxGame.SetAudioPaused`**: only two callers remain in `Runtime/`: `UI/PauseView.cs` (Esc menu open/close) and `BackgroundPower.cs` ("Pause while minimized"). No other caller touches `AudioPause.Hold`, `AudioListener.pause`, or `FfxGame.SetAudioPaused` (also enforced by the IL-scanning EditMode test `AudioPauseTests.OnlyOwnerInitiatedPausesHoldProcessAudio`). `DeferredAudioHold`, `LoadHoldAudio`, and `RevealAudio` are removed.
- **Volume / gain paths**: `OptionsPanel.cs` sets `AudioListener.volume` / `GameAudio.Gain` (Master × Background user settings) and `FfxGame.SetAudioVolume` (Music/Sfx/Voice sliders); `AudioPolicy.cs` zeroes listener volume only for `--mute`; `AudioReplacementView.cs` and `MovieView.cs` follow the game's own native audio events/holds.
- **Decision on `LoadCoverRule.DuckAudio` (`Saves/LoadCover.cs`, `Setup/LoadingScreen.cs`, `GameAudio.LoadDucked`)**: **Keep.**
  - On every base-game transition — room changes, battle start/end, battle results, movie-to-room, game over, title load, and free-control field load (`code == 1`) — `LoadCoverRule.DuckAudio` is **never** engaged (`0` ducks across all `--rlf-music-gaps`, `title-reload`, and field-load runs).
  - It engages **only** during FFXU's synthetic Load-Anywhere teardown (`_leaving && !_sawChange`): escaping an abandoned battle and clicking through its Victory Fanfare / results screen (~10.7 s), skipping a movie and settling (~0.4–2.0 s), tapping Cancel through the Triangle menu (~1.3 s), waiting out an in-flight map change (~0.7 s), or leaving an active cutscene/dialogue (~0.25 s). Without it, loading a save from inside a battle plays battle hits, flee SFX, Victory Fanfare, and confirm clicks under a Loading Screen — something the base game never did because it cannot load from battle/cutscene/movie.
  - Once the loaded save's map change or event restart begins (`_sawChange = true`), `DuckAudio` clears immediately before the loaded room's import, `RoomLoadHold`, or `FoliageRevealHold`, so the loaded room's music plays straight through its loading screen.

### 2. What the holds protected (B95 & B190)
- **B95 (no early scenes/voices before room shows)**: `StateView3D.TickLoadHold` and `FoliageRuntime` still hold `GameHost.HoldPause` (native `ffxu_set_paused`) for the full room-load and foliage-reveal durations while leaving `AudioPause` untouched. Existing `room-remastered-x1` logs confirm event frame `ef` stays parked (0–17) throughout 1.3–3.4 s room and foliage holds until reveal, while `ffx-rust-audio-feeder` mixes already-playing music/ambience independently and `GameRate::STALL` (0.25 s) relaxes ×2/×4 stretchers to 1× without underruns.
- **B190 (no battle-start music stutter)**: Live `--rlf-music-gaps` runs at ×1 and ×2 in both Remastered and Classic recorded `startPauses=0`, `endPauses=0`, and `startUnderruns=0` even across cold 527–3,022 ms room holds on `/btlmap/bsil/bsil07_a/` and 336–464 ms post-battle foliage reveal holds.

### 3. Edge cases
Verified by code inspection, EditMode tests, and live runs:
- **Esc opened during a load & hold ending while Esc is held**: While `LoadingScreen.Shown` is true, `host.Capture` blocks Esc behind the screen; if Esc opens during the grace period or `--no-loading-screen`, `PauseView.Open` holds both `AudioPause` and `GameHost.HoldPause`. When `RoomLoadHold` or `FoliageRevealHold` finishes underneath, it releases only its own `HoldPause` owner; Esc keeps both paused until `PauseView.Resume()` releases them (also `PauseView.ReadOpenInput` does not gate `_open == true` on `host.Captured`, so Esc can always close).
- **Minimize during a load**: `BackgroundPower.TellPause` shares both `AudioPause` and `GameHost.HoldPause`; load holds finishing underneath leave minimize active, and restore releases cleanly (`minimize-pause`: 1/1 balanced `"Pause while minimized"` hold, `active=0 native=0`).
- **F7 during a load**: Never touches `AudioPause` or `LoadDucked`; switching Remastered -> Classic during a reveal hold sets `HoldAllowed = false` and releases `_revealPauseOwner` immediately (`FoliageRevealHoldTests.LiveClassicNeverHoldsAndReleasesWhenSwitchedTo`).
- **Load-anywhere from battle, cutscene, dialogue, movie, field menu, map change**: All 7 places verified live (`load-anywhere-remastered` + `load-anywhere-extra`); all `+LoadDucked`/`-LoadDucked` pairs balanced (3/3 and 3/3), 0 audio pauses, `GameAudio.LoadDucked == false` afterwards.
- **Game over**: `LoadCover` stays idle during Game Over -> Title reload (0 pauses, 0 ducks); attempting a save load during Game Over (`code == 11`) hits `Act.Fail` -> `LoadCover.Fail()` in the same frame before `LoadingScreen.LateUpdate`.
- **Title reload**: Verified live (`title-reload`: 4 title reloads across Classic/Anywhere slots, autosaves, quick saves — 0 pauses, 0 ducks across 10 room holds and 5 foliage holds).
- **Logging & cleanup**: Every `AudioPause` acquire/release logs holder name, duration, active count, and room context; every `LoadDucked` acquire/release logs duration and room context; `LoadingScreen.OnDestroy`, `PauseView.Dispose`, and `BackgroundPower.OnDestroy` all release their holds.

## Fixes & commits
- No defects found requiring code fixes.
- `f2c971fe7`: merged `ffxu-dev` (`a2299de1b`, B268 `macalania-cloister`, orthogonal files) cleanly into `lane/load-audio`.

## Checks

### Compile & EditMode tests
- Pre-merge (`3571001a6`):
  - `tools/unity.sh check`: PASS (`FFXU compile ok`).
  - `tools/unity.sh test EditMode "AudioPause|LoadHold|ResultsLoadFlash|BackgroundPower|PauseView|FoliageRevealHold|LoadAnywhere|LoadingScreen"`: **151/151 pass**.
- Post-merge (`f2c971fe7`):
  - `tools/unity.sh check`: PASS (`FFXU compile ok`).
  - `tools/unity.sh test EditMode "AudioPause|LoadHold|ResultsLoadFlash|BackgroundPower|PauseView|FoliageRevealHold|LoadAnywhere|LoadingScreen"`: **151/151 pass**.
- `python3 -I tools/check-privacy.py`: clean.

### Mutation tests (run independently)
1. Injected `AudioPause.Hold(_loadHoldPauseOwner, true)` in `StateView3D.TickLoadHold` -> `tools/unity.sh test EditMode "AudioPause"` **FAILED** (`5/6`, `OnlyOwnerInitiatedPausesHoldProcessAudio`: `Expected: <empty> But was: < "FFXU.Runtime.StateView3D" >`). Reverted cleanly.
2. Mutated `LoadCoverRule.DuckAudio => Immediate` -> `tools/unity.sh test EditMode "LoadAnywhere"` **FAILED** (`21/23`, failed both `TheCoverHoldsFromThePressToTheLoadedRoom` and `LeavingABattleOrSceneDucksOnlyUntilTheLoadedRoomMapJumpBegins`). Reverted cleanly.

### Live runs (`3571001a6`, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/load-audio-review`, developer saves)
| Run | Host | Audio pauses (+/−) | LoadDucked (+/−) | Room / Foliage holds | Result |
| --- | --- | --- | --- | --- | --- |
| `battle-remastered` (`--rlf-music-gaps`, ×1 & ×2) | x-boss | **0/0** | **0/0** | 3 (max 1,313 ms) / 3 (max 1,012 ms) | PASS (`startPauses=0, endPauses=0, startUnderruns=0`) |
| `battle-classic` (`--rlf-music-gaps`, ×1 & ×2) | x-left | **0/0** | **0/0** | 3 (max 3,022 ms) / 0 | PASS (`startPauses=0, endPauses=0, startUnderruns=0`) |
| `room-rlf-remastered` (`--rlf-mode=room --rlf-room-devsave=33 --rlf-music-gaps`) | x-boss | **0/0** | **0/0** | 3 (max 1,684 ms) / 2 (max 1,150 ms) | PASS (`bsil00->mihn00`, `wait=1689ms, pauses=0, underruns=0`) |
| `load-anywhere-remastered` (`Cutscene,Battle,Movie,Title`) | x-left | **0/0** | **3/3** (2,526 / 10,734 / 1,984 ms; 0 on Title & field) | 9 (max 3,393 ms) / 4 (max 1,389 ms) | PASS (`longest black 0.00 s`) |
| `load-anywhere-extra` (`Dialogue,FieldMenu,MapChange`) | x-boss | **0/0** | **3/3** (252 / 1,277 / 729 ms; 0 on field reloads) | 3 (max 1,606 ms) / 1 (1,178 ms) | PASS (`longest black 0.00 s`) |
| `title-reload` (4 loads, Classic & Anywhere) | x-boss | **0/0** | **0/0** | 10 (max 1,400 ms) / 5 (max 974 ms) | PASS |
| `minimize-pause` (`--selftest-background --minimized=pause`) | x-boss | **1/1** (`"Pause while minimized"`, 8,300 ms; 0 on boot) | **0/0** | 2 / 1 | PASS (`active=0 native=0` on restore) |

### Sweep (`3571001a6`, x-left)
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/load-audio-review tools/xleft.sh sweep 7 15 27`: **3/3 PASS, 3/3 exact** (`7`: mean 9.224, `15`: mean 6.897, `27`: mean 6.681; median / worst 6.897 / 9.224).
- Cleaned both boxes afterwards (`--host x-left clean --all`, `--host x-boss clean --all`).

## Follow-ups (optional, non-blocking)
- In `LoadingScreen.LateUpdate`, checking `host.GameStopped` alongside `Started` would clear `LoadCover` and `LoadDucked` immediately if the native core crashed mid-load rather than waiting for `RoomLimit`/`AskLimit` (not audible since `GameHost.OnGameStopped` detaches `GameAudio`, and relaunch uses a new process).
- In `ResultsLoadFlashTest.RunRoomChange`, waiting for `!FoliageRuntime.Instance.RevealHolding` in addition to the 1.0 s post-reveal window would cover foliage reveal holds longer than 1.0 s (e.g. `mihn00` at 1,150 ms).

## Owner check
Play in Besaid (Remastered, ×1 and ×2): walk into a new room (or jump to Mi'ihen / Kilika Temple), fight and win a battle through the results screen back to Besaid, and load a save from the title screen and from free control — music and ambience should play continuously through every loading screen and transition with no cut-outs or battle-start stutter, while opening Esc and minimizing with "Pause while minimized" still pause and resume sound cleanly.
