# Fixed: the scene stalled after a movie's natural end

Found in the B6 `audio-movies` review (2026-12-03). N2 reproduced it on `b2b7a03`: both players in an overlapping pair stalled, with `0x10` queued but no voice bank access. The Unity movie view and the Unity audio queue were not the cause.

## Symptom

Developer save 22 is the Luca arrival (`lchb0201`, map 267). There, movie 24 (`LCI_us.webm`) plays and ends on its own. In some runs the scene then never goes on:

- No character loads (c001, c005).
- No map change.
- The selftest fails with `no map change within 120 s after the movie's natural end` (before 2026-12-04: `timed out (movie phase 3)`).

The game itself keeps updating at 13-19 fps, so it is not a hang.

Skips never stall. On a skip the stream is released after about 16 chunks, and the scene continues to map 377.

## Where the scripts stand

The scripts come from worker 0, entry 6 of the event (disassembled with `ffx script disasm`; the output stays out of the repository).

Before the voice line:

1. `0xb000 MovieStart(24, 0x2500)`: pause at the end (bit 0x2000).
2. `0xb009` (the movie camera wait), then `0xb00b` (the destroy wait), then `0xb004` (close).
3. About 20 `reqw0` and `op_77` waits on other workers' entries.
4. A fade.

Then comes the first voice line: `iVoiceRead 0x1123d1c1` (FMOD command 0x10), then `iVoiceStart` (0x0f).

In every run, healthy or stalled, the game's own end path runs the same way. Seen with `FFX_HOST_WATCH`:

- `PhyFMVPlayerManager_isVideoAtEndFrame` is polled 700-990 times until it answers true.
- Then `graphicVideoClearPlaying`, `graphicDestroyFmv` and `PVideoPlaybackWin32_terminate` run.
- `g_FMVSkipped` is not used at a natural end.
- The 13 NPCs of the next shot register (n061 ... f021).

In both run types, the script pushes the voice commands 0x10 and 0x0f (logged with `FFX_AUDIO_LOG=1`). What happens next differs:

- **Healthy runs:** the FMOD manager reads `Sound_PC/voice/us/ffx_us_voice07_bank00.fsb` at once, and c001 registers.
- **Stalled runs:** that bank is **never read**. The voice never plays, so the script's voice wait (`Native_VoiceIsPlaying` and `SoundWait`, which read `SndGetStreamState`) never ends.

Unity writes nothing to the game at a natural end. `MovieView` only closes its own picture, and the movie's sound is muted only for a replacement, which these runs did not have.

## Reproducer

The stall is load-dependent. Two players at once stalled 2 of 2 times:

```sh
export FFX_GAME_DIR="${FFX_GAME_DIR:-$(tools/find-game.sh)}"
run() {  # NAME
  FFX_AUDIO_LOG=1 FFX_HOST_NOTES=1 FFX_NO_STEAM=1 timeout 330 tools/capped.sh nice -n 10 \
  tools/headless-env.sh xvfb-run -a -s '-screen 0 1280x720x24' \
    .build/player/linux64/FFXUnity.x86_64 -screen-width 1280 -screen-height 720 \
    -logFile "$PWD/.scratch/stall/$1.log" --data-dir="$PWD/.scratch/stall/$1-data" --language=en \
    --assume-focus --selftest-movie --movie-natural --devsave=22
}
mkdir -p .scratch/stall; run a & sleep 20; run b; wait
grep -nE 'movie terminated|audio command 0x10 |voice07_bank00|register\(c001|ffx selftest' .scratch/stall/*.log
```

`FFX_HOST_NOTES=1` prints the native notes (`movie terminated`, `movie stream released`), and `FFX_AUDIO_LOG=1` the FMOD commands.

## Evidence (B6 review, the lane's player at 653d91d)

Logs are in the review worktree's `.scratch/review/` (local only).

| Run | Conditions | Movie stream at release (frames read / played) | fps after the end | Result |
|---|---|---|---|---|
| `movie-nat.log` | selftest, machine busy | (no notes) | - | stalled |
| `movie-nat2.log` | selftest, machine busy | 1,622,016 / 1,621,376 | 18.8 | stalled |
| `nat3.log` | selftest, one player | 1,609,728 / 1,607,424 | 25.4 | continued (PASS) |
| `nat-long.log` | no selftest, one player | 1,609,728 / 1,606,400 | 26.8 | continued |
| `nat4.log` | selftest, two players | 1,609,728 / **1,609,729** | 13.3 | stalled |
| `nat5.log` | selftest, two players | 1,613,824 / **1,613,848** | 14.6 | stalled |
| upstream `ffx-rust --gfx-null --clock real` (`upstream/run1/`) | one host, load average 56 | 1,200,128 / 1,193,600 | - | continued |

What the table shows:

- **Played against read.** In 2 of the 4 stalls (`nat4`, `nat5`), the mixer had played past the movie PCM it had read: the stream ran dry before the game released it. Every healthy run released with frames left unplayed. `movie-nat2` stalled with frames left, so this is a lead, not proof.
- **Frame rate.** The stalls ran at 13-19 fps after the end; the healthy runs at 25-27.
- **Underruns.** The device-queue underrun count does not track the stalls.
- **Upstream.** In the one upstream headless run, the stream read only 1.2 M frames for the same movie, against 1.6 M under Unity. The movie's audio is paced differently in our build.

## Suspects, in order

1. **ffx-unity's audio feed under load** (`native/ffx-unity-core/src/platform.rs` `AudioQueue`; ffx-host's feeder mixes as the device queue asks).
   - The movie's user stream is mixed from the game's read callback at the device's pace. When Unity's pulls fall behind, or stop and restart, the stream can run dry before the game's terminate.
   - Check how the FMOD manager's voice load behaves after the movie stream is released while dry. ffx-host `audio/movie.rs` `Movie::mix` mixes past the PCM it has.
2. **The FMOD manager thread on the real clock.** ffx-unity runs `real_clock: true`, so `FmodManager_tick` calls the original. Check whether the command queue (`Fmod_PushCommand` 0x006fa300 → queue run 0x006fa7e0) stops serving 0x10/0x0f after the stream release under load. Upstream `ffx-host/src/clock.rs` `fmod_tick`.
3. **Our `Fmod_PushCommand` wrapper** (`native/ffx-unity-core/src/media.rs` `push_command`). It pushes no extra commands here, because nothing is replaced (`before`/`after` are empty), so it is the least likely. Rule it out with a run without the wrapper.

## Cause and fix (N2)

With the workaround, five overlapping pairs reached map 377: **10/10 continued**, against **0/2** on `b2b7a03`. Both instrumented before runs stalled; after the fix, both traced runs reached 377 and the first `0x10` handler returned a voice event. Local evidence: `.scratch/voice-stall/{baseline-summary,trace-summary,fixedtrace-summary,player-gate}.txt` and the trace excerpts.

The demuxer closes the movie's audio packet ring at EOF. `AudioRead` exits its inner packet loop when `CDataFrameQueue_Front` returns null, but enters it again while PCM samples are still requested. Its outer loop only stops on `player+0xd8 == 1`, which neither EOF nor teardown set. This traps the FMOD manager inside `EventSystem::update`, even after another thread releases the movie stream. Neither `0x10` nor `0x0f` can reach a handler. The loop is the original's: ffx-host's port of `AudioRead` matches `FFX.exe`. What differs is where the read runs. ffx-host runs the callback on the FmodManager thread, where FMOD runs it on its own stream thread. The stream need not run dry in the mixer: both exact-baseline failures still had unplayed frames at release.

`native/ffx-unity-core/src/movie_eof.rs` sets the decoder's stop flag when the active PCM read sees null from its own ring, preserving partial PCM and leaving the unread part silent. It resets the flag at audio init. Teardown wakes the queue and waits for the in-flight PCM call before freeing the decoder. No timeouts or retries. See the [upstream write-up](../../upstream/ffx-host-movie-audio-eof.md).

To inspect the path, set `FFXU_FMOD_TRACE=1` together with `FFX_HOST_NOTES=1`. The first logs queue head/tail and synchronous slot, voice read/start and event state, and PCM entry/exit; the second logs frames read and played at stream release. Neither adds trace hooks when off. For unrelated hangs, dev builds accept `--atel-stall`: one line per worker (entry, opcode/operand, wait state) after ten seconds of unchanged worker state during updates. It is off unless requested and ignored by release players.
