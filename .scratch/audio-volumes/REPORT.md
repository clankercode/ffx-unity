ready 0c8612e48

# B470 audio-volumes: report

## Cause

The Music, Voice and Sound effects levels (`ffxu_set_audio_volume` → `media::set_volume`) reached FMOD only from the
game's own main loop (`Sg_MainLoop`, `levels_pending`). The Esc/Settings menu holds the game thread, so a slider or
mute changed there was not applied: the owner's Music slider (bvyt09, map 198) and Music mute in a cutscene
(mihn02, map 334) did nothing. Master was already Unity-side (`GameAudio.Gain`) and worked.

## Fix and the class it covers

- Each bus now carries the player's level inside FFXU's own mixer (`AudioQueue::fill_at`, Unity audio thread),
  ramped over 240 frames (5 ms) so there is no click. `media::set_volume` sets it at once, whether the game runs or not.
- `LEVEL_OF_BUS` (buses.rs): music → Music, ambience → Sound effects, voice → Voice, effects → Sound effects,
  movie → Master only.
- In bus mode the game's own 0x43-0x45 level commands get 100, so nothing scales twice. Whole-mix mode is unchanged.
- Levels set before the bridge existed are seeded at start (game.rs). `ffxu_audio_set_buses` re-applies them on a
  mode change.
- Replacement tracks (AudioReplacementView) take the player's levels and re-apply them at once on a change
  (`OptionsPanel.ApplyGameVolumes` → `LevelsChanged()`).
- Class: every slider and mute reaches every bus it names, in any room, cutscene or battle, held or running, because
  the level now lives in the one mixer every game sound passes through. The census test reads every FEV project
  (1260) and checks each sound's bus against the slider it names: music 89+89, ambience loops 1894, loop one-shots 74,
  non-loop effects 13104, voice 18112.
- State: new `audio_bus_level_heard` (per-bus RMS after the player's levels and pauses).
  `audio_bus_level_out` is the stretcher's level, measured before them.

## Tests that failed first

With the mixer level stubbed back to the old path, all four new native tests failed:
- `a_level_changed_while_the_game_is_held_applies_at_once`
- `a_level_set_before_a_track_starts_still_holds_after_it_starts`
- `each_level_reaches_the_buses_it_names`
- `every_game_sound_reaches_the_slider_it_names` (census, needs FFX_Data.vbf)

These also pass:
- `bus_mode_keeps_the_game_levels_at_full_and_master_its_own`;
- `every_bus_has_a_level_and_only_the_movie_follows_master_alone`;
- 3 EditMode tests (AudioVolumesTests: player levels replace the game levels, unset levels keep them, a change
  applies without a game update).

## Checks

- Native: clippy clean; full core run 918 passed / 0 failed / 2 ignored. Level/census filter 18/0 after the last change.
- `tools/native.sh` build + install OK.
- `tools/unity.sh check`: FFXU compile ok. Player build succeeded.
- EditMode filter `Audio|Options|Settings|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`:
  282 total, 281 passed, 0 failed, 1 skipped.
- Live, x-left GPU (`--audio`; headless runs are muted), `--selftest-audio-volumes`. Music level heard by the
  device (`audio_bus_level_heard[0]`, RMS):
  - Field, devsave 73, map 198 (bvyt09): PASS.
    - Esc menu: full 0.0398, slider 0 → 0.0000, muted → 0.0000, back 0.0203.
    - Play: full 0.0436, 0 → 0.0000, muted → 0.0000, back 0.0357.
    - The music kept playing underneath (level before the player's level 0.02-0.06 throughout).
  - Cutscene, devsave 22, map 267, no control: PASS.
    - Menu: full 0.0103, 0 → 0, muted → 0, back 0.0568.
    - Play: full 0.0421, 0 → 0, muted → 0, back 0.0419.
  - log-scan: 0 exceptions on both runs.

## Pictures/clips and cost

No pictures: the check is numeric, from the mixer output in the log.
Cost: one multiply per sample per bus on the audio thread, plus a 5 ms ramp on change; too small to measure apart
from the mixer. Not benchmarked separately.

## Follow-ups

- Battle not checked live. Battle sound goes through the same buses and mixer, so the fix should cover it.
- Map 334 (mihn02) not run itself. The cutscene run on map 267 covers the same path (a cutscene with no control).
- Headless runs (x-boss or x-left) always pass `--mute`, so audio self-tests must be GPU x-left runs (noted in
  docs/dev-tools.md).
- `audio_bus_level_out` is a misleading name now that `audio_bus_level_heard` exists; rename it later if tools allow.

## Owner check

In a build, open Esc › Settings during field play (e.g. Besaid) and move the Music slider to 0, then mute Music.
The music should go silent at once while the menu is still open, and come back when you raise it or unmute.
Do the same during a cutscene (e.g. Mi'ihen) and in a battle, and try Voice and Sound effects too. Each one should
change only its own sounds, at once.
