# Lane N2 `voice-stall`: the scene stalls after a movie's natural end

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree);
- `docs/lanes/known-issues/movie-natural-end-voice-stall.md` (the whole finding, the reproducer and the
  suspects);
- `docs/building.md` ("Running the game", and the paragraphs on `tools/headless-env.sh` and on sound in automated
  runs);
- `native/ffx-unity-core/src/platform.rs` (`AudioQueue`), `native/ffx-unity-core/src/media.rs` (`push_command`);
- upstream ffx-rust: `crates/ffx-host/src/clock.rs` (`fmod_tick`), `crates/ffx-host/src/audio/movie.rs`
  (`Movie::mix`), and the host's audio feeder.

Write in English.

## Goal

After Luca's movie (developer save 22, movie 24) plays to its natural end, the scene always goes on, at any machine
load. Find the cause, fix it in `native/`, and prove the fix with repeated runs under load.

## Scope

1. **Reproduce.** Use the write-up's two-player reproducer to get a stall on the current `ffxu-dev`, with
   `FFX_AUDIO_LOG=1` and `FFX_HOST_NOTES=1`. Record the rate (stalls out of runs).
2. **Trace.** Add tracing behind an environment flag (off by default, no cost when off) to the FMOD manager path:
   - the command queue's head and tail around the end;
   - `serve_sync`;
   - the 0x10 (voice read) handler;
   - the voice stream's open state;
   - the movie stream's frames read and played at its release.

   Find where the voice read stops being served.
3. **Fix the cause.** Don't add a timeout or a retry that hides it. If the fault is in our code (`AudioQueue`, the
   feeder pacing, the `Fmod_PushCommand` wrapper), fix it there. If it's in upstream ffx-host, keep `upstream/`
   read-only:
   - put the smallest safe workaround in `native/`;
   - write the fault up in `docs/upstream/` for the owner to decide on (no PR).
4. **A dev-only stall line.** When no Atel worker has made progress for 10 s while the game is still updating, log
   one line per worker with its wait state (the entry, the opcode it waits on). It's off in release builds and
   costs nothing per frame when quiet. Later script hangs will use it.
5. **Update the write-up:** the cause, the fix and the evidence. Move it to "fixed" when the gate passes.

## Gate

- `tools/native.sh` clippy is clean, and the tests pass with and without the game. Add a test for the fixed path
  (for example, the movie stream running dry before release, then a voice read is served).
- At least 10 natural ends under load (two players at once, as in the reproducer): 10 of 10 continue to the next
  map. Report the before rate next to this one.
- Skips still continue: 3 runs with `--selftest-movie --devsave=22` without `--movie-natural`.
- `--selftest-audio --devsave=7` passes: about 240,000 frames in 5 s, no underruns.
- The Unity compile and EditMode tests pass, and the Linux player builds.
- Privacy is clean, and nothing of the game is in git.

## Rules for this lane

- Every player run goes through `tools/capped.sh nice -n 10 tools/headless-env.sh xvfb-run -a ...`, with
  `FFX_NO_STEAM=1` and its own `--data-dir` under your `.scratch/`.
- Players are muted by default when headless. Don't pass `--mute` to the movie or audio self-checks, because it
  skips the game's mix.
- Free memory is often under 10 GB, so run at most two players at once.
- Lane B15 (classic-fidelity) is moving the native ABI to version 3 (an FXDR glow flag). Don't change
  `ffxu_abi_version`. If you need an export, add it in its own `abi/` file.
- Kill only your own processes, by exact PID.

Commit in your worktree as `lane(voice-stall): ...`. When the gate passes, send the lead `ready <hash>`. The report is
at most 400 words.
