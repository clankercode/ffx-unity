# Movie PCM read past the demuxer's EOF traps the FMOD manager thread

Observed with ffx-rust `0bdfabe4`, embedded in FFXU on the real clock. Reproducer: FFXU developer save 22, movie 24 left to end on its own, two players at once (see the [FFXU issue and reproducer](../lanes/known-issues/movie-natural-end-voice-stall.md)).

**The fault is in ffx-host's threading, not in the port of `AudioRead`.**

- **What the port does.** `ffx-pcui/src/video.rs::bridge::audio_read` matches `FFX.exe` (oracle `pc_ui.rs`). On a null `CDataFrameQueue_Front` it leaves only its inner packet loop. Its sample loop ends only when the samples asked for are written, or when `player+0xd8` is 1.
- **Where the read runs.** In the original, the read callback (`0x00a27ee0`) runs on FMOD's stream thread (`docs/formats/audio-platform.md`, "Threads"). ffx-host instead runs it from `EventSystem::update` (`audio.rs::movie_reads`), on the game's FmodManager thread.
- **What happens at a natural end.**
  - `ffx-movie/src/mkv.rs::demux_loop` closes the audio packet ring.
  - A read that finds the decoder dry and the ring closed and drained calls `Front` forever. Nothing sets `+0xd8`: it was `0xcdcdcdcd` in both traced stalls.
  - The FmodManager thread never returns to its command queue, so the script's voice read `0x10` and start `0x0f` never run, and the scene waits on the voice for good.
  - The feeder thread and the game keep running.
- **Why load matters.**
  - The host asks for a chunk whenever its mix position crosses a 0x1000-frame boundary (`audio/movie.rs::Movie::mix`).
  - `Movie::new` does not read the stream's length (`exinfo +4`), so the host can ask for PCM past the end of the movie's audio.
  - The feeder keeps the audio mix in real time. Under load, the game's frames, and with them its terminate, likely fall behind that mix, so such a read is more likely to happen before the stream is released.

**A second, related race.** ffx-host's `Sound::getOpenState` answers "ready" at once, and its `Sound::release` returns at once. So `AudioShutdown` (on the game thread) can clear the Vorbis state and destroy the packet ring while a read is still running on the FmodManager thread.

**Suggested upstream fixes (for the owner to choose):**

- Keep a movie read from blocking the command queue: run the read callback off the FmodManager thread, as FMOD's stream thread does, or stop asking for chunks once the stream's length has been read.
- Make `Sound::release` of the movie stream wait for a read in flight. Close the packet ring before that wait, so a read blocked in `Front` can leave.

**What FFXU does instead** (`native/ffx-unity-core/src/movie_eof.rs`, no upstream change):

- When the active read's own `Front` returns null, it sets the existing stop flag `+0xd8`. It resets the flag at `AudioInit`.
- It serialises reads with `AudioShutdown`, after closing the ring to wake a blocked read.
- There is no timeout, no retry, and no reordering of FMOD commands. Samples already decoded are kept; the rest of the buffer stays the host's zero fill.
