# B470 audio-volumes: every volume slider and mute reaches its sound, in every room

Owner reports, build 212, Remastered. Read only their text, screenshots and `snapshot.txt`; never load or copy a
report's saves.

1. `.scratch/owner-2026-12-16h/reports/2026-12-16_1606_bvyt09/` (Via Purifico, map 198 `bvyt09`, field): "In this room, the music volume slider
   doesn't adjust the music. Only master adjusts it. We might need to do a review of all the sound channel stuff for
   volume and make sure it's correctly wired up."
2. `.scratch/owner-2026-12-16h/reports/2026-12-16_1628_mihn02/` (Highroad agency front, map 334 `mihn02`, cutscene): "re music not muting, it also
   doesn't mute for me now if i change settings > audio > music > mute."

## What is known

- Settings: `Runtime/UserSettings.cs` ~105 (Mute*), `Runtime/UI/OptionsPanel.cs` ~442 (rows) and ~1716
  (`game.SetAudioVolume(AudioVolume.Music, ...)`). Native: `native/ffx-unity-core/src/audio.rs` and the carried
  ffx-sound-mix-buses patch (B24 audio-buses: music and ambience at 1×, others stretched). B356 esc-music, B34
  focus-audio and B331 also touch levels.
- Likely class: the music the player hears in these rooms isn't on the Music bus (an event/cutscene track, a
  "sound effect" that is really music, a voice-bus track, or a second music player the game starts by script), or a
  room/cutscene start re-applies the game's own volume over ours.

## Do

1. Census every sound the game plays (bank, sequence, bus) and which FFXU bus and slider each reaches; find what
   these two rooms play and why the Music slider misses it.
2. Fix the class: every music-like track goes through the Music level and mute, and no game path resets a level after
   FFXU sets it. Re-apply levels on room/cutscene/battle start if the game writes them.
3. Tests that fail first: a rule test over the census (every music sequence maps to Music), and a native test that a
   level set before a track starts still holds after it starts.
4. A short table in `docs/` (audio section) of buses, what's on each, and which slider controls it.

## Checks

- `tools/native.sh clippy`, `tools/native.sh test` (if native changes), `tools/unity.sh check`,
  `tools/unity.sh test EditMode "Audio|Options|Settings|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live, developer saves only, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/audio-volumes`: a room with field music and a
  cutscene with music, Music at 0 / muted / full, measured from the mixer output (levels logged), not by ear.
