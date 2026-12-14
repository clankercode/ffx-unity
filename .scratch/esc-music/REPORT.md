ready bb500a68d

## Regression cause
`33d4a8366` (2026-12-04, *hold the game's sound in place under the Esc menu*) made music stop under Esc: `PauseView.Open` added `FfxGame.SetAudioPaused(true)` → `AudioQueue::set_paused(true)`, fading and freezing the entire native `AudioRing` (before B24 split buses in `a133d9206`). `4829ce514` (B81) moved that boolean hold into `AudioPauseHolds`; `dd8f0c419` (B279) only removed loading holds.

## What holds under each setting
- **Settings › Audio › Music in the Esc menu**: **Keeps playing** (default; old settings get default) or **Pauses**; CLI `--esc-music=play|pause`; toggles live under Esc.
- **Keeps playing** (`AudioBusMask.NonMusic = 0x1C`): native per-bus rings (`buses.rs`, `platform.rs`) fade/freeze `VOICE`, `EFFECTS`, `MOVIE` over 240 frames (~5 ms) via one FFI call (`ffxu_audio_set_paused_buses`) while `MUSIC` and `AMBIENCE` stream undipped. Movie `heard_frames()` stays frozen; stretched `MusicAtGameSpeed` keeps pre-pause tempo while paused stretched buses stay frozen. `AudioReplacementView` sets `ignoreListenerPause` on replacement music and looping ambience while one-shot SFX, voice and `MovieView` pause.
- **Pauses** or **Pause while minimized** (`AudioBusMask.All = 0x1F`): all 5 buses and Unity clips pause. Overlap holds `All`; un-minimizing under Esc restores music/ambience only. Rust/C# only (no Lua API needed).

## Tests (fail before / pass after)
- **Fail before**: native 4/6 new mask tests failed on whole-ring pause; EditMode `AudioPause` 4/4 new tests failed (6/10 existing passed).
- **Pass after**: `tools/native.sh clippy` (0 warnings), `tools/native.sh test linux` (677/677), `tools/unity.sh check` (ok), `tools/unity.sh test EditMode "AudioPause|BackgroundPower|PauseView|OptionsPanel|UserSettings|PcSettings|Buses"` (90/90), `LoadHoldTests|UiOrderTests|SelfTestRetapGuardTests` (33/33), `tools/unity.sh build linux64` (0 errors), `python3 -I tools/check-privacy.py` (clean).

## Live x-left levels (`--audio`, dev saves, 0 errors; cleaned)
- Field (`--devsave=8`, default+minimize): before music=0.04542, amb=0.00270; 5 s Esc (`0x1c`) music=0.04301, amb=0.00230, voice/fx/movie=0.00000 (Parakeet STT `""`); after music=0.03339; minimized (`0x1f`) all=0.00000; restored music=0.03257.
- Field (`--devsave=8`, `--esc-music=pause`): before music=0.03975; 5 s Esc (`0x1f`) all=0.00000 (STT `""`); after music=0.04103.
- Voice+SFX (`--devsave=6`, default): before voice=0.03054 (max 0.11324, STT `"Mm-hmm."`), fx=0.04137, amb=0.01297; 5 s Esc voice/fx=0.00000, amb=0.01818 (STT `""`); after fx=0.01878.
- Movie (`--devsave=22`, default): before movie=0.06273, music=0.01109; 5 s Esc movie=0.00000, music=0.01627; after movie=0.08068. `--selftest-movie --movie-natural --media-menu-pause --esc-music=pause`: PASS (0.00000, queue 4688→4688).
- `sweep 7 15 27`: 3/3 exact PASS (7: 9.222, 15: 6.888, 27: 6.681).
- Kept in `.scratch/esc-music/`: `settings-audio-play.png`, `settings-audio-pause.png` (inspected).

## Owner check
Open Esc in Besaid Village: music keeps playing while voice/SFX/movies pause; flip Settings › Audio › "Music in the Esc menu" to **Pauses** (or `--esc-music=pause`) to silence it live; minimize with "Pause while minimized" to silence all audio.
