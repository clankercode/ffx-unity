# Audio and movies

GameAudio consumes the native 48 kHz mix on Unity's DSP thread. Game sound
settings already apply to that mix; the replacement view reads the native
volume holds for its own AudioSources instead of applying them a second time
to stock sound.

F8 toggles local media replacements. Register a Unity AudioClip by kind and id
with `AudioReplacements.Register`, or a movie by basename (`lci`, or a specific
language such as `lci_us`) with `RegisterMovie` / `RegisterMovieFile`. Register
on the main thread; dispose the returned token before unloading its assets.
Newer registrations take precedence for the same key. A movie replacement
can keep the native soundtrack. End requests the game's native movie skip.

Volumes: `FfxGame.SetAudioVolume(AudioVolume kind, int level)` sets the
player's own level (master, music, voice, sound effects; 0..100) through the
game's settings commands at the next native update (`ffxu_set_audio_volume`).
`AudioVolume` is numbered as the native call (0 master, 1 music, 2 voice, 3
sound effects); `AudioKind` (no master) stays the replacement registry's key.
A replacement's hold (music or voice at 0) stays on top of the level, and a
level change while held does not unmute it. `AudioHolds().levels` reads the
levels back (-1 where the game's own settings rule). `MovieView.Volume`
(0..1) scales a replacement movie's own soundtrack, times the game's master.

Original WebM is extracted on demand to the classic cache of the player, not
shipped. A fresh Luca extract was 33,946,139 bytes and took 0.32 s on the
development machine. Unity 6.3 on Linux decoded its VP8 picture directly
(1280 × 720 at 30000/1001 fps); Windows playback was not verified.
The Unity video player draws it without playing its audio: audio
continues in the game mix. Movie state owns pause, seek and lifetime. The
native skip asks the decoder to seek to EOF and tells the game scripts that
the movie ended. The scripts still own teardown.

Player checks (use the isolated launch, fresh data directory and Steam-off
settings from `docs/building.md`):

- `--selftest-audio --devsave=7` replaces the sea with a generated tone.
  Add `--media-seconds=120` for the Besaid sample, or `--media-battle` for
  a battle sample. The verdict reports native mix queue delay separately
  from Unity's DSP buffer capacity; neither measures hardware latency.
- `--selftest-movie --devsave=22` checks the movie picture and skip; add
  `--movie-natural` to let it end normally. `--movie-screenshot=PATH`
  requests a local screenshot before the end. Never commit it.

A startup `FMOD Error! Fail to create SFX project` for the JP `0001.fev`
SFX bank also occurs in the reference player. The supported archive has
`0000.fev` but no `0001.fev`; the native event system reports file not found
and the game clears only that bank. Other projects load. This is not a
Unity output-device error.
