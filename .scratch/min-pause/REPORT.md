ready 6549eac0

# Lane B81 `min-pause`: report

## States and options

Settings › Display adds two rows beside **In the background** (`--background=full|save`, default Save power), each with a short note beneath it and command-line pinning (`(command line)` + `pc-binding-fixed` greying):

- **Pause while minimized** (`UserSettings.PauseWhileMinimized`, default `Off`, `--minimized=pause|run`): pauses game + sound only in `WindowState.Hidden` (minimized), never while `Unfocused` (visible behind another window or on another desktop).
- **Frame limit when unfocused** (`UserSettings.UnfocusedFrameLimit`, default `30`, choices `15, 30, 60, 90, Unlimited (-1)`, `--unfocused-fps=N|unlimited`): applies only in `Unfocused` under Save power, never above the player's own `FrameLimit` (`Unlimited` keeps the player's pace + VSync). Greyed when In the background is Full speed. Old `settings.json` files without these fields load `Off` and `30`.

| State | Save power + Pause Off | Save power + Pause On | Full speed + Pause Off | Full speed + Pause On |
|---|---|---|---|---|
| **Focused** | Player pace, game + sound run | Player pace, game + sound run | Player pace, game + sound run | Player pace, game + sound run |
| **Unfocused** | `min(player, unfocusedCap)` fps, VSync 0 (or player pace if Unlimited); game + sound run | Same (never paused) | Player pace; game + sound run | Player pace; game + sound run (never paused) |
| **Hidden (minimized)** | Unity 10 Hz / 1 pic/s (30 Hz in movie); native `ffxu_set_hidden` skips draws; game + sound run | Unity 10 Hz / 1 pic/s (incl. movies); `HoldPause` + `AudioPause` hold game + sound; `ffxu_set_hidden` stays off (0 updates, no restore wait) | Player pace; game + sound run | Player pace; `HoldPause` + `AudioPause` hold game + sound |

## Shared sound hold

`Runtime/AudioPause.cs` (`AudioPauseHolds` / `AudioPause`) wraps `PauseHolds` to share both process-wide sound pause flags (`AudioListener.pause` for Unity clip sources and `FfxGame.SetAudioPaused` for the native game mix) between `UI/PauseView.cs` (Esc menu) and `Runtime/BackgroundPower.cs` (Pause while minimized). Both flags flip only on `0 -> 1` and `1 -> 0` transitions, so minimizing with Esc open, or opening Esc while minimized, never releases the other holder's pause. `SyncNative()` applies a pending native hold if the window was minimized before the game bridge booted. Game updates use the existing shared `GameHost.HoldPause`.

## Behavior per game mode while minimized and paused

- **Movie (FMV):** parking at the update boundary freezes `state.frame`, `media::movie_read` stops consuming FMOD stream packets when `game::parked()` is true, `AudioPause` freezes native mix (`MovieHeard`) and replacement `_sound` (`AudioListener.pause`), and `MovieView` pauses `VideoPlayer` via `game.IsPaused`. On restore, pause and audio release together on the restore frame; `MovieView` resumes in step on the `MovieHeard` clock.
- **Battle:** CTB/ATB, animations, Overdrive timers, effects, ragdolls and battle audio are all driven by the game update loop and FMOD mix; all freeze cleanly and resume without catch-up (`discount_hold`).
- **Cutscene:** Atel scripts, animations, message windows, and voice/music/ambience freeze together and resume in sync.
- **Title / Name entry:** title animation and Prelude music pause/resume cleanly; `NameEntryView` keeps typed text untouched while the game and sound underneath pause.
- **Autosave & play time:** map-entry autosave (`ffx_000`) and simulation updates stop completely (at most 1 in-flight update finishes before parking; `discount_hold` prevents catch-up on resume). Note: `Atel_PlayTimeUpdate_0086ca20` on the native vsync thread still increments `Save.PlayTime` during any boundary park (matching the original PC Esc menu, `native/ffx-unity-core/src/game.rs:107-131`); freezing `Save.PlayTime` while minimized would require a native change (none made here).

## Minimized CPU before vs after (x-left, 60 s, real X11 iconify, `--api glcore --exclusive`)

Measured from `/proc/self/stat` and `/proc/self/task/*/stat` (`%` of one core; main-thread work excludes limiter sleep and present wait; GPU timer n/a on glcore):

| Metric (60 s minimized, save 7) | Before (`Pause Off`) | After (`--minimized=pause`) |
|---|---:|---:|
| **Whole process CPU** | **85.8%** | **5.0%** (-94.2%) |
| `ffx-game` | 44.7% | 0.0% |
| `game thread 0x1` | 31.9% | 1.1% |
| `FFXUnity.x86_64` | 6.7% | 2.2% |
| `ffx-rust-audio-` | 0.9% | 0.2% |
| `threaded-ml` / `UnityGfxDeviceW` | 0.4% / 0.3% | 0.4% / 0.2% |
| Main thread work (per s; mean / p95 / p99 ms) | 61.06 ms/s (6.11 / 8.10 / 9.12) | 17.55 ms/s (1.75 / 3.36 / 3.68) |
| Frames/s / Pictures/s (gap) | 10.0 / 1.00 | 10.0 / 1.00 |
| Game updates / event frames | 1801 (29.97/s) | 0 (0.00/s, event +0) |
| Mix / Heard / Underruns | 48017/s / 2884608 / 0 | 0/s / 0 / 0 |
| Restore first picture / resume | +8.2 ms (waited 36.1 ms hidden) | +11.0 ms (update +11.0 ms, audio +11.0 ms) |

GPU/CPU environment lines:
- Before (`before-60s.log`): `GPU during the run: others 1.2% on average, 2.8% at most (12:34:27 Xwayland:1.9,gnome-shell:0.9), over 88 samples; GPU busy 15% on average; shader clock 800-800 MHz, memory clock 100-875 MHz; box CPU busy 18% on average, 54% at most`
- After (`after-60s-pause.log`): `GPU during the run: others 1.2% on average, 2.5% at most (12:56:56 Xwayland:1.7,gnome-shell:0.8), over 88 samples; GPU busy 15% on average; shader clock 800-800 MHz, memory clock 100-875 MHz; box CPU busy 15% on average, 43% at most`

## Self-test runs and checks

- `tools/xleft.sh run --api glcore --exclusive --timeout 300 -- --devsave=7 --language=en --frame-limit=90 --selftest-background --background-seconds=60` -> **PASS** (real X11 iconify; unfocused 30.0 fps; minimized 85.8% CPU, 29.97 updates/s, 0 underruns, restore +8.2 ms).
- `tools/xleft.sh run --api glcore --exclusive --timeout 300 -- --devsave=7 --language=en --frame-limit=90 --selftest-background --minimized=pause --background-seconds=60` (`6549eac0`) -> **PASS** (real X11 iconify; unfocused 30.0 fps unpaused at 29.97 updates/s; minimized 5.0% CPU, 0 updates, event +0, 0 heard frames, 0 underruns; restore released on restore frame, first picture +11.0 ms, first update +11.0 ms, audio heard +11.0 ms; focused again 29.99 updates/s, mix 48015/s, 0 underruns).
- `tools/xleft.sh run --api glcore --timeout 300 -- --devsave=7 --language=en --frame-limit=90 --selftest-background --unfocused-fps=15` (`6549eac0`) -> **PASS** (unfocused 15.0 fps, main work 191.87 ms/s vs ~345 ms/s at 30 fps, game 29.98 updates/s, 0 underruns; `GPU during the run: others 3.5% on average, 34.6% at most, shader clock 800-800 MHz, box CPU busy 16% on average`).
- `tools/xleft.sh run --api glcore --timeout 300 -- --devsave=7 --language=en --frame-limit=90 --selftest-background` (`6549eac0`) -> **PASS** (default 30 s; unfocused 30.0 fps; minimized 83.9% CPU, 29.98 updates/s, 0 underruns, 902 hidden frames skipped, restore +10.8 ms; `GPU during the run: others 3.6% on average, 33.3% at most, shader clock 800-800 MHz, box CPU busy 26% on average`).
- `tools/xleft.sh sweep 7 15 27` (`6549eac0`) -> **PASS** (`3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: 6.910 / 9.320`; save 7: 9.320, save 15: 6.910, save 27: 6.668).
- `tools/unity.sh check` -> `FFXU compile ok` (0 errors).
- `tools/unity.sh test` -> `1348 total, 1341 passed, 0 failed, 7 skipped` (all 56 `BackgroundPowerTests` and all `PcMenuTests` allocation checks pass).
- `python3 -I tools/check-privacy.py` -> `privacy: clean`.
- Box cleanup: `tools/xleft.sh clean` (emptied 345M) and `tools/xleft.sh --host x-boss clean` (empty).

## Left in `.scratch/min-pause/`

- `PROMPT.md`, `REPORT.md`, and `evidence/` (`before-60s.{log,gpu-others.txt}`, `after-60s-pause.{log,gpu-others.txt}`, `unfocused-15fps.{log,gpu-others.txt}`, `default-30s.{log,gpu-others.txt}`, `sweep-report.md`) — only the cited logs and sweep summary.
