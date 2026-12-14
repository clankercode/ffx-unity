land
reviewed head 02bd1d884

## Audit summary
- **History & pause holds**: Verified against `33d4a8366` (whole-ring pause on Esc), `4829ce514` (`AudioPauseHolds` shared with "Pause while minimized"), and `dd8f0c419` (removed loading holds). IL scan (`AudioPauseTests.OnlyOwnerInitiatedPausesHoldProcessAudio`) and runtime grep confirm only `PauseView` (Esc/Settings/Saves/Rename/Mods/Operations) and `BackgroundPower` (minimize) hold `AudioPause`; loading, bug report, free camera, AtelView, StateOverlay, MapView, and ModRuntime hold `GameHost.HoldPause` only, and cutscene skip cancels on Esc open.
- **Native**: Per-bus `BusRing` pause/fade (`PAUSE_FADE = 240`), `ffxu_audio_set_paused_buses`, and `set_paused_buses` lock ordering (`self.ring` held across `paused_mask.swap` and per-bus fade counter updates, matching `fill_at`) are thread-safe. Found and fixed three edge cases (below).
- **Unity `AudioSource`s**: Audited all `AudioSource` sites (`GameAudio`, `AudioReplacementView`, `MovieView`). `MovieView._sound` never sets `ignoreListenerPause` and pauses under both `NonMusic` and `All`. `AudioReplacementView` sets `ignoreListenerPause` only for `Music` and looping `Sfx` (ambience) under `NonMusic`, and clears it under `All` (minimize or Pauses). Found and fixed a listener-pause ordering race and stale pooled flag (below).
- **Settings & UI**: Defaults to `Keeps playing` (`PauseMusicInEscMenu = false`) for both fresh and legacy `settings.json`; live toggle works while Esc is open; CLI `--esc-music=play|pause` beats saved pref without mutating it. Inspected `.scratch/esc-music/settings-audio-play.png`, `settings-audio-pause.png`, and refreshed live captures; found and fixed missing `commandLine:` pinning on the row (below).

## Findings and fixes
1. **Native 2× ring alignment oscillation, movie-only `heard_frames` drift, and full-pause `GameRate` stall dip** (`3f16c8d67`):
   - `BusMix::plan_paused` computed absolute `align_want` from *estimated* `expected`, so WSOLA frame variance at >1× kept `ring_queued[MUSIC] != ring_queued[MOVIE]` indefinitely after Esc closed; switched to signed `align_delta` applied to *actual* emitted `e` so real-time buses lock in 1 block.
   - `AudioQueue::push_buses` tracked `MOVIE.max(VOICE)` while `AudioRing::ref_queued` tracked `MOVIE`, causing `heard_frames()` to drift if `MOVIE` was paused alone; aligned both to `MOVIE`.
   - `AudioQueue::plan` only set `was_paused` when called during a pause, so `ALL_MASK` (which stops the feeder) skipped `GameRate::resume()` and stalled back to 1×; replaced with atomic `needs_rate_resume` set in `set_paused_buses`.
   - Tests failed before (3/3: `realtime_bus_realigns_in_one_block_at_2x_despite_wsola_variance`, `movie_only_pause_freezes_heard_frames_while_voice_plays`, `full_bus_pause_resumes_game_rate_without_stall_dip`) and pass after.
2. **Replacement music/ambience dip race on Esc open/close and stale pooled `ignoreListenerPause`** (`6bf2f5247`):
   - `AudioPauseHolds.Hold` set `AudioListener.pause = true` before invoking `MaskChanged`, letting Unity's audio thread briefly pause replacement music/ambience; reordered to notify `MaskChanged` before pausing and after unpausing, and cleared `Source.ignoreListenerPause` in `AudioReplacementView.Channel.Stop()`.
   - Test `MaskChangeRunsBeforeListenerPauseAndAfterListenerUnpause` failed before and passes after.
3. **Settings › Audio row missing `commandLine:` lock and greying** (`b28544665`):
   - `OptionsPanel` passed raw `overrideArg: "esc-music"` without `commandLine: EscMusicOverridden`, leaving `row.CommandLine = false` / ungreyed on valid CLI overrides and falsely showing `(command line)` on unknown values; switched to `commandLine: EscMusicOverridden` and clarified the Audio page note.
   - Test `EscMusicCommandLineOverrideMarksRowFixedAndIgnoresUnknownValue` failed before and passes after.
4. **Raw `Application.Quit` in `EscMusicTest` broke `QuitCodesTests`, and `--esc-music-minimize` ran after closing Esc** (`02bd1d884`):
   - Replaced `Application.Quit` with `SelfTestExit.Quit` (`QuitCodesTests` failed before, passes after) and moved `--esc-music-minimize` inside the open Esc menu to verify live `NonMusic → All → NonMusic → None` overlap restoration.
- Merged `ffxu-dev` first (`c8e355443`).

## Checks
- `tools/native.sh clippy`: pass (0 warnings).
- `tools/native.sh test linux`: pass (781 passed, 0 failed, 0 game-gated skipped; 680/680 `ffx-unity-core` unit tests).
- `tools/native.sh build linux` & `tools/native.sh install-unity linux`: built at `3f16c8d67`, verified `ffxu_audio_set_paused_buses` export and byte-identical plugin in built Linux64 player.
- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "AudioPause|BackgroundPower|PauseView|OptionsPanel|UserSettings|PcSettings|Buses|QuitCodesTests|LoadHoldTests|UiOrderTests|UiWarmGlyphsTests|SelfTestRetapGuardTests"`: 138/138 passed (0 failed, 0 skipped).
- `tools/unity.sh build linux64`: `Succeeded (0 errors)`.
- Live on `x-left` (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/esc-music-review`, dev saves, `--audio`, 0 errors in all runs):
  - Field default + minimize while Esc open (`--devsave=8 --minimized=pause --esc-music-minimize`): before `music=0.03829 amb=0.00215 listener=0.04873`; 5 s Esc (`0x1c`) `music=0.04075 amb=0.00238 voice/fx/movie=0.00000 listener=0.04593`; minimized-in-Esc (`0x1f`) all 5 buses `0.00000`, `listener=0.00000` (Parakeet STT `''`); restored-in-Esc (`0x1c`) `music=0.03346 amb=0.00288 voice/fx/movie=0.00000 listener=0.04056`; after close (`0x00`) `music=0.03607 listener=0.03887`. PASS.
  - Field `--esc-music=pause` (`--devsave=8`): before `music=0.03822`; 5 s Esc (`0x1f`) all buses `0.00000`, `listener=0.00000` (Parakeet STT `''`); after `music=0.04035`. Inspected `settings-play.png` and `settings-pause.png` (greyed `(command line)` + `Pauses (this run)`). PASS.
  - Voice + SFX default (`--devsave=6 --esc-music-wait-bus=voice`): before `voice=0.03274(max 0.11324)` (Parakeet STT `'Mm.'`), `effects=0.03978`, `ambience=0.01985`; 5 s Esc (`0x1c`) `voice=0.00000 effects=0.00000 movie=0.00000 ambience=0.01760` (Parakeet STT `''`); after `effects=0.01910 ambience=0.00977`. PASS.
  - Movie during Esc default (`--devsave=22 --esc-music-wait-bus=movie`): before `movie=0.06053 music=0.01105 amb=0.00663` (Parakeet STT `'I'`); 5 s Esc (`0x1c`) `movie=0.00000 music=0.01602 amb=0.01032` (Parakeet STT `''`); after `movie=0.07988 music=0.04778`. PASS.
  - Movie lip-sync across Esc open/close in default `Keeps playing` (`--selftest-movie --movie-natural --movie-speed-check --movie-speed-pause --devsave=22 --audio`): Esc opened mid-`LCI_us.webm` (`mask=0x1c`, 543 ms) and closed (`0x00`); `movie lip sync` 1st/99th percentile `-17.8 / 17.0 ms`, extremes `-45.6..45.2 ms`, `0` movie sound slips, `0` reader gaps, worst off drift line `12.3 ms`; PASS.
- `sweep 7 15 27`: 3/3 exact PASS (7: `9.334`, 15: `6.893`, 27: `6.680`).
- Cleaned `x-left` (`--host x-left clean --all`, removed 564M) and local temporary scratch artifacts; `python3 -I tools/check-privacy.py` clean.

## Follow-ups
- While Esc is open, `AudioReplacementView.Update()` returns early when `game.SnapshotUpdate` is unchanged, so moving the per-bus Music volume slider in Settings › Audio updates native music immediately (and Master updates all clips via `AudioListener.volume`), while replacement music's per-bus gain updates on Esc close. Pre-existing, minor.

## Owner check
Open Esc in Besaid Village (or during a cutscene/movie): music and ambience keep playing while voice, SFX, and movies pause (closing Esc keeps movie lips in sync); flip Settings › Audio › "Music in the Esc menu" to **Pauses** (or pass `--esc-music=pause`) to silence all audio live; with "Pause while minimized" on, minimizing while Esc is open silences everything and restoring brings back only music and ambience.
