review min-pause: land with follow-ups
addff73e4b746771a92f8a585940443538ebcfb5

Independent review of `lane/min-pause` (brief `docs/lanes/briefs/B81-min-pause.md`, report at `792eb175`, last code commit `6549eac0`). Merged latest `ffxu-dev` (`c3fcc847` at `051e7f0f`, then `89d67ac0` at `addff73e`, resolving `OptionsPanel.cs` to keep both B81's rows beside "In the background" and B11's "Cutscene width"). No code bugs were found in B81's implementation.

## Code and behaviour audit

1. **Only minimized.** `BackgroundPolicy.GamePaused` is `pauseWhenMinimized && state == WindowState.Hidden` (never `Unfocused`, never visible behind another window or on another virtual desktop; native Wayland reports `Unknown` → `Unfocused`). With the default `Off`, `GamePaused` is false, `GameHidden` (`ffxu_set_hidden`) and its restore wait in `BackgroundPower.Update` (`leavingHidden` before `ChangedAt`), and `Plan` (default cap 30, 30 Hz hidden movie loop) match B61/B69 unchanged.
2. **Shared sound hold.** `AudioPause` (`AudioPauseHolds` wrapping `PauseHolds`) is the sole writer of `AudioListener.pause` and `FfxGame.SetAudioPaused` across the codebase (verified by grep). Flips occur only on `0 → 1` and `1 → 0`. Verified all orders (Esc → minimize → restore → Esc; minimize → restore → Esc → close; minimize + pad Esc on KDE where focus stays true → restore → close; quit via `OnApplicationQuit`/`OnDestroy`/`PauseView.Dispose`; title/room/battle/movie; bridge booting while minimized via `SyncNative`): no leaked holds, double releases, or wrong-transition flips.
3. **Movies.** Verified live on x-left (`--api glcore --devsave=22 --language=en --selftest-movie --movie-natural --movie-speed-check --movie-lip-trace --minimized=pause`, real X11 iconify for 5 s mid-movie): while minimized, `paused=True`, `videoPlaying=False`, `audioHeld=True`, `nativeFrame 100→100`, `videoFrame 95→95`, `updates 150→150`, `MovieHeard 3.136→3.136 s`, `AudioHeardFrames 416560→416560`, +0 underruns, 0 slips. After restore, `MovieView.HoldOnSound` absorbed the 4 frames decoded during the first 100 ms hidden frame and resumed in step on `MovieHeard`: `+1.0..+5.0 s` `heard - shown` was `69.7–109.1 ms` (vs `77.3 ms` pre-minimize and `85.3 ms` DSP buffer; `ShownLead` `-12.5..+18.2 ms`, under 1 frame), 0 slips, 0 ms reader gaps, `selftest-movie: PASS`.
4. **Play time.** `Save.PlayTime` still increments on the native vsync thread (`Atel_PlayTimeUpdate_0086ca20`, `native/ffx-unity-core/src/game.rs:107-131`) while parked, matching the PC Esc menu. Acceptable to land B81 without native changes (simulation updates and map-entry autosave stop, and no native edits are in scope), tracked as follow-up 1 below.
5. **Unfocused cap.** `BackgroundPolicy.Plan` applies `UnfocusedFrameLimit` only in `Unfocused` under Save power, clamped via `Math.Min(player.TargetFrameRate, unfocusedCap)`, keeping player limit and VSync for `Unlimited` (`-1`), greyed and disabled under Full speed (`enabledWhen`), and pinned by `--unfocused-fps=`.
6. **Settings.** Visually verified on x-boss (`--headless`) at both `1280×720` and `1920×1044` (default, Full speed greying, and `--minimized=pause --unfocused-fps=15` CLI pinning): both rows and notes render cleanly with no clipping or overlap; CLI pinning shows `(command line)` and greying (`pc-binding-fixed`) without mutating saved prefs; old `settings.json` files load `Off` and `30`.
7. **`docs/dev-tools.md`.** All 4 hunks are confined to `## In the background` (lines 356–425); no other lanes' sections were dropped or garbled.
8. **Tests.** `BackgroundPowerTests` (56 tests) check `Plan`, `GamePaused`, `GameHidden`, CLI parsing, `AudioPauseHolds` flip counts and `SyncNative`, real temp-file `settings.json` load/clamp/override, and `OptionsPanel` row text/greying/pinning against independent expectations.

## Self-test re-runs (x-left, `--api glcore --exclusive --timeout 300`, save 7, 60 s phases, `051e7f0f`)

| Metric (60 s minimized, real X11 iconify) | Default (`Pause Off`) | `--minimized=pause` |
|---|---:|---:|
| Whole process CPU (% of a core) | **88.6%** | **5.0%** (-94.4%) |
| `ffx-game` / `game thread 0x1` / `FFXUnity.x86_64` | 46.7% / 32.4% / 7.0% | 0.0% / 1.0% / 2.3% |
| Main thread work (ms/s; mean / p95 / p99 ms) | 63.59 (6.36 / 8.17 / 8.84) | 18.08 (1.81 / 3.34 / 3.71) |
| Render thread / GPU (minimized; focused render) | n/a / n/a (focused 119.05 ms/s, 1.32 ms/pic) | n/a / n/a (focused 121.04 ms/s, 1.35 ms/pic) |
| Frames/s / Pictures/s (gap) | 10.0 / 1.00 | 10.0 / 1.00 |
| Game updates / event frames | 1801 (29.97/s, event +1803) | **0** (0.00/s, event +0) |
| Mix / Heard / Underruns | 48000/s / 2885632 / 0 | **0/s / 0 / 0** |
| Hidden skips (`ffxu_set_hidden`) | 1802 frames, 1801 fills, 131962 meshes, 1801 shadows | 0 (flag off) |
| Restore first picture / resume | **+4.7 ms** (waited 22.2 ms hidden) | **+11.0 ms** (audio +11.0 ms, update +22.1 ms; released on restore frame) |

GPU/CPU environment lines:
- `--minimized=pause`: `GPU during the run: others 1.3% on average, 2.5% at most (13:45:19 Xwayland:1.7,gnome-shell:0.8), over 88 samples; GPU busy 15% on average; shader clock 800-800 MHz, memory clock 100-875 MHz; box CPU busy 14% on average, 43% at most` → **PASS** (agrees with report's `5.0%`, 0 updates, 0 underruns, restore within a frame).
- Default (without `--minimized=pause`): `GPU during the run: others 1.3% on average, 2.7% at most (13:56:25 Xwayland:1.9,gnome-shell:0.8), over 88 samples; GPU busy 14% on average; shader clock 800-800 MHz, memory clock 100-875 MHz; box CPU busy 19% on average, 44% at most` → **PASS** (agrees with report's `85.8%`, 1801 updates, 0 underruns, restore within a frame).

## Checks

- `tools/unity.sh check` (`addff73e`): `FFXU compile ok`.
- `tools/unity.sh test` (`addff73e`, stamped): `1388 total, 1381 passed, 0 failed, 7 skipped` (all 56 `BackgroundPowerTests` passed).
- `tools/xleft.sh sweep 7 15 27` (`051e7f0f`): **PASS** (`3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: 6.910 / 9.352`; save 7: `9.352`, save 15: `6.910`, save 27: `6.667`).
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- Box cleanup: `tools/xleft.sh clean` (emptied `414M`) and `tools/xleft.sh --host x-boss clean` (emptied `242M`).

## Follow-ups

1. **Freeze `Save.PlayTime` while minimized-paused (native).** `Atel_PlayTimeUpdate_0086ca20` on the native vsync thread still advances `Save.PlayTime` during a boundary park (`native/ffx-unity-core/src/game.rs:107-131`, matching the original PC Esc menu). While brief Esc pauses counting is expected, leaving the game minimized for hours with "Pause while minimized" On inflates saved play time (contrary to the brief's intent that the save clock pause with the game). Add a native option or hold mode so minimized-pause (or all boundary parks, if the owner prefers) excludes parked time from `Save.PlayTime`.
2. **Pause movie decoder on the minimize frame (`MovieView.cs`, minor).** `MovieView.LateUpdate` checks `game.IsPaused` (`boundary.parked`), which stays false until the in-flight game update finishes; combined with `BackgroundPower` switching immediately to 10 Hz, `VideoPlayer` decodes ~3–4 frames before pausing and `HoldOnSound` holds ~100 ms on restore to re-align. Checking `host.PauseHolds.Held` alongside `game.IsPaused` would stop `_video` on the minimize frame itself.
