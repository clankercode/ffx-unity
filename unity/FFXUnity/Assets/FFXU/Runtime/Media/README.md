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
can keep the native soundtrack. `RegisterMovieFile` takes only a full local
path (no drive-relative `C:file`, no UNC share, no `\\?\` or `\\.\` device path) to an existing `.webm`,
`.mp4`, `.m4v` or `.mov` file; a pack confines it to its own folder with the
`root` argument or `AudioReplacements.AllowedRoots`. End requests the game's
native movie skip; with "Skip the intro" on, the opening movie (movie id 0,
`OPN_us`/`OPN_jp`, room 371) is skipped as soon as the game allows it.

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
continues in the game mix.

Live 60 fps movies (lane B119, `Runtime/Look/FrameGen/`): Settings › Graphics › Movies › "60 fps movies" (default On since 2026-12-07 at the owner's pick, Remastered only; Classic always plays the game's 30 fps exactly) runs AMD FidelityFX FSR 3 Optical Flow v5 + midpoint optical-flow vector field + bidirectional flow-warped interpolation in Unity compute shaders (`FfxuFsr3OpticalFlow.compute` and `FfxuFsr3Interpolate.compute`, MIT) at source resolution (1280 × 720) before `MovieUpscaler` (FSR 1). To generate the midpoint frame between consecutive source frames, display buffers one source frame (33.4 ms) and advances the decoder target by +1 source frame so the shown picture stays locked to the heard sound clock (B18 lip sync). Hard shot cuts are caught by AMD's 3×3 spatial histogram KL-divergence detector paired with a normalized luma MAD guard and repeat the source frame instead of cross-blending. Above ×1 speed, while paused/seeking, in Classic look, or when the adaptive frame-budget guard trips, playback falls back to plain 30 fps without stuttering. All GPU render targets and compute buffers are released when a movie ends, on F7 to Classic, on a room change, and on quit. Dev flags: `--movie-fg=off|fsr3` overrides the setting for a run; `--movie-clip=DIR` records every shown frame asynchronously as JPEGs plus `frames.csv` (`frame,shown_time_s,source_frame,generated,cut,wall_time_s`); `--selftest-movie-fg` runs spike still capture (`--movie-fg-spike=DIR`), 4-excerpt cost benchmarks (`--movie-fg-bench`), or 60 fps gallery capture (`--movie-fg-capture=DIR`).

Widescreen movie side fill (lane B155, `Runtime/Media/MovieSideFill.cs`, `FfxuMovieFill.shader`): when a window is wider or taller than 16:9, both Classic and Remastered draw a smooth ambient fill behind the bars (progressive ½ → ¼ → ⅛ Dual-Kawase downsample into half-float linear targets, 13-tap separable Gaussian blur, and 4-tap cubic B-spline upsample with 0.30 ambient darkening and fixed spatial dither, updated once per shown movie frame including FSR 3 midpoint frames). At 16:9 or with `--movie-fill=off`, no fill targets are allocated and plain black bars are shown.

Movie state owns pause, seek and lifetime; the
picture also pauses while the native updates are parked (F12's developer
panel, `FfxGame.IsPaused`), and a movie that does not loop holds its last
frame. The stock picture is shown behind the game's movie frame by the
native queue's mean delay, the time-stretch's mean delay at other speeds and
Unity's DSP buffer (about 200 ms, capped at 0.5 s), so it meets its sound; it holds a frame when it runs ahead. The offset
was not measured against a real output device. When the decoder supports it,
nonstandard speeds follow the measured native movie rate, with a small rate
adjustment (at most 8%) to correct drift instead of periodic seeks. A seek
still catches the picture up when it is more than a second behind, as after a
decoder restart from frame 0 while the game's movie is seconds in (a refused
skip, a replacement that appears, goes or fails to decode). A seek takes time
to land (0.07 to 0.34 s on test-box) while the game moves on, so it aims that
far ahead (the rate times the longest recent seek, at most 1 s), starts no
second seek while one is in flight, and refines once (never more) if the
picture lands more than 0.25 s behind. A picture ahead is held rather than
sought back unless it is over a second of play ahead. A paused movie does
not move and never refines, so Escape never jumps. The measured rate belongs to the native
movie: a pause or a decoder restart keeps it, and only the next movie starts
again from 1×. Known issue: a replacement with its own soundtrack
(`ReplaceSound`) plays that sound through the `VideoPlayer`, so at speeds other
than 1× the drift trim also changes that soundtrack's speed, by up to 8%
around the movie's rate. The native movie owns
its ending; when it cannot keep up with the requested speed the picture runs
slower too. At normal speed the decoder retains its original timing policy.
At speeds other than 1× the game's whole mix (field and battle music, voices,
effects and the movie's own sound, an FMOD stream in the same mix) is
time-stretched to the game's speed at its own pitch
(`native/ffx-unity-core/src/stretch.rs`, behind the `TimeStretch` trait). The
mixer is paced by the output queue, so a stretch that plays R frames' worth
in one makes it mix R times as fast. The rate follows the game's measured
updates (30 a second at 1×, never past the requested speed), so a game that
cannot keep up is not outrun by its sound; at 1×, and when the updates stall
for a quarter of a second (a pause, a menu, a load), the mix is played as it
is, with what the stretch held handed back without a gap (a 10 ms cross-fade
from the stretch's position, a fraction of a frame, to the input's whole
frames); the stretch starts again on its first splice, itself a cross-fade. The stretch runs on the
mixer's thread, allocates nothing per block, adds at most 26.7 ms (two of the
longest periods searched), and costs about 40–75 µs a 33 ms block. It is a
pitch-synchronous overlap-add: a steady tone keeps its pitch to 0.02 cents,
speech and the stereo image come through as they are, but attacks in dense
music are smeared a little more than by a spectral stretch (see the lane
notes). `GameState.AudioStretch*` reports the rate, the delay, the frames in
and out and the cost per block. The audio self-test below reports them and
fails when the sound does not change speed with the game.

The skip (End, or "Skip the intro"): in the press frame the picture goes
(black until the game ends the movie), the movie's read callback delivers
only silence from then on, and the mixed sound not yet handed to Unity is
dropped (the output queue held silent). At the next game update the movie
channel's volume is set to 0 (`PVideoPlaybackWin32_setVolume`) and the queue
flushed again. Once the movie has shown frame 2 (`+0x6e4` set; the same writes
at frame 0 hung the game thread in ff33's live test), and unless the game
forbids skips there (`+0x74e`), the game's own armed-skip writes follow
(`PhyFMVPlayerManager_handleInput`: frame 0xfffe, `g_FMVSkipped`, finished,
playing cleared). ffx-rust's `PVideoPlaybackWin32_seek` is a stub, so nothing
seeks: the scripts see the end and tear the player down. What can still be
heard after the press is what Unity's own DSP buffer already holds (up to
1024 x 4 frames, 85 ms at 48 kHz). A request names the movie's open
(`seq`), so it never applies to a later movie on the same player.

Player checks (use the isolated launch through `tools/headless-env.sh`, a
fresh data directory and the Steam-off settings from `docs/building.md`).
Self-tests are muted by default (`docs/dev-tools.md`, "Sound in automated
runs"): the game's mix runs at its normal pace and the checks below read it,
so they pass muted. Add `--audio` to hear them.

- `--selftest-audio --devsave=7` replaces the sea with a generated tone.
  Add `--media-seconds=120` for the Besaid sample, or `--media-battle` for
  a battle sample. The verdict reports native mix queue delay separately
  from Unity's DSP buffer capacity; neither measures hardware latency.
  With `--speed=N` it also reports the sound's speed (mixed frames in per
  played frame out), the stretch rate, delay and cost per block, and fails
  when the sound does not speed up (or slow down) with the game. Add
  `--media-stall` to park the game for 0.4 s halfway through the sample (a
  stall in play: the stretch switches off and back on); it fails unless
  both switches happened and the step across a switch's join is at most
  twice the largest across any other join (no click). Add
  `--media-no-stretch` for the baseline without the stretch (the mix as it
  is at every speed, `ffxu_audio_set_stretch(0)`). Every underrun since the
  start (the first eight) is logged with its game update, to match against
  the `ffx-host: hitch: update N` lines.
- `--selftest-movie --devsave=22` checks the movie picture and skip. Its
  `ffx: movie skip trace:` lines cover the ten Unity frames after the press:
  the press frame and the frame the picture went (the same), the mix and
  output levels, the movie's reads after the press (their peak RMS must be
  0), and in game updates when the channel was silenced, the skip applied
  and the player terminated. Add `--movie-natural` to let it end normally
  (up to 300 s). After a natural end the scene must reach a new map within
  120 s; otherwise it fails with "no map change within 120 s after the
  movie's natural end", the known stall in
  `docs/lanes/known-issues/movie-natural-end-voice-stall.md` (it shows
  under load). That failure is known and does not block this lane.
  Add `--movie-speed-check --speed=2` to log the active picture duration,
  measured native rate, largest display step, count of excused steps, and
  the longest still picture while the movie ran (not paused).
  A step over two frames fails unless it is forward and the presentation
  interval accounts for it at the decoder rate. Add `--movie-speed-live`
  to switch speed while the picture is visible (to 2×, or
  `--movie-speed-live-to=N`), and `--movie-speed-pause` to
  check that Escape holds the picture and resumes without a jump (it needs
  `--movie-speed-check` and `--movie-natural`; the run fails at once without
  them, since a skipped movie goes before the pause steps run). Use a real
  GPU (`tools/test-box.sh (not published)`) for cadence checks. `--movie-catch-up --movie-natural
  --speed=2` (without `--movie-speed-check`, which would count the restart as
  a jump) restarts the decoder twice from frame 0: at movie second 5 it
  registers the stock movie's own cached file as its replacement, and at
  second 12 removes it again. Each time the picture must be back within 0.25 s
  of the game's movie time no more than 1 s after its first frame; the
  `ffx: movie catch-up:` lines give the lead when it came back, the time to
  settle, the seeks and how long the last one took to land (the
  `catch-up trace` lines follow it every 0.1 s meanwhile). `--movie-screenshot=PATH` requests a local screenshot
  before the end.
  Never commit it. Both exit on their own after the verdict
  (a 15 s fallback exit covers a stalled quit).

Latency: the audio selftest measured a native mean queue of 112.5 ms plus
Unity's DSP buffer capacity of 85.3 ms (1024 x 4 at 48 kHz). The brief's
target of under 120 ms in total is **not met: about 200 ms before the
device**. The DSP buffer is the project's `ProjectSettings/AudioManager.asset`
setting, which this lane does not own.

A startup `FMOD Error! Fail to create SFX project` names the run
language's `SFX/<US|JP>/0001.fev` (US in this lane's runs). The original game
asks for that bank too and FMOD answers file not found: the game folder has
no `0001.fev` (ffx-rust's docs/host.md, "6 projects loaded ... 0001.fev is
missing in the game folder"; docs/formats/audio-platform.md). The other
projects load and no sound is lost. The warning is explained here, not
silenced; it is not a Unity output-device error.
