# Lane B18 `movie-speed`: movies play at the game's speed, with clean, pitch-true sound

Read `docs/lanes/RULES.md` first; its rules apply here.

## Why

The owner, 2026-12-04, build 011, game speed ×2:
> "yuna's [movie] played after cloister, but it played at 1x and like skipped forward 0.5s every 0.5s or
> thereabouts. It should have played at 2x. And when we play FMVs at higher speeds, keep the volume on and pitch
> shift the audio so it's correct and faithful. Take care to use the best audio algorithms we can so the result
> comes out clean."

## The cause (found by the lead)

`Runtime/Media/MovieView.cs` plays the movie with Unity's `VideoPlayer` at 1× on unscaled time and follows the
game's movie frame only by seeking, at most once every 0.5 s, when the two drift more than 0.25 s apart. At ×2 the
picture runs at 1× and jumps half a second every half second.

## What to build

1. **The picture at the game's speed.** Set the `VideoPlayer`'s `playbackSpeed` to the game's speed (×0.25 to ×8,
   including ×1.5), changed live when the speed changes, and keep the seek only as a correction for real drift.
   Check the decoder keeps up at ×4 and ×8 on x-left; if it can't, drop frames rather than fall behind, and say
   where the limit is.
2. **The sound at the game's speed, at its own pitch.** Movies' sound comes through the game's mix (and a
   replacement's own soundtrack through Unity). At any speed other than ×1:
   - the sound plays at that speed with its pitch unchanged (time-stretch, not resampling: no chipmunk voices);
   - it stays audible (no muting at higher speeds);
   - it stays in sync with the picture (measure it);
   - **quality:** use a high-quality time-stretch, not a naive overlap-add. Candidates: Signalsmith Stretch (MIT;
     there are Rust bindings), a WSOLA or phase-vocoder implementation under MIT or Apache-2.0. **No GPL or LGPL**
     (Rubber Band and SoundTouch are out). Compare two candidates on a voice-heavy movie and on music at ×1.5 and
     ×2, and pick by listening artefacts (phasiness, transient smear, warble), with the clips kept in
     `.scratch/b18/`.
3. **The rest of the game's sound at other speeds.** Check what the game's own sound does today at ×1.5 and ×2
   (the field and battles: music, voices, effects). If it is muted, sped up or dropped, apply the same stretch
   there if it can be done cleanly and cheaply, and report what you found either way.
4. **Cost:** the stretch runs off the main thread, with no allocation per audio block, and adds under 30 ms of
   latency. At ×1 nothing changes (bypass).

## Checks

- **A movie at ×1, ×1.5 and ×2** (a developer save before a movie, or `--loadpack`; say which):
  - the movie ends at real time ≈ its length ÷ speed;
  - no picture jumps over 2 frames;
  - the sound's pitch matches ×1 (measure a voice's fundamental, or a tone);
  - audio and picture in sync within 45 ms.
- **Listening:** short clips at ×1.5 and ×2 of the chosen stretch, kept in `.scratch/b18/` and listed in the report,
  so the owner can listen.
- **Real GPU:** one visible run on x-left (`tools/xleft.sh`) at ×2.
- Native tests for the stretch (a sine's frequency is preserved; the length scales), EditMode tests, a Linux
  build, the privacy check, and third-party code listed in `THIRD-PARTY-NOTICES.md`.

## Files

- **You own:** `MovieView.cs`'s timing, a new native time-stretch module (`native/ffx-unity-core/src/stretch.rs` or
  similar) and its hook into the game's mix (`audio.rs`), and their tests.
- **Coordinate with** lane review-voice-stall (N2's review) if it is still running: it changed the movie end path.

Commit in your worktree, `lane(movie-speed): ...`. When a slice is green, ask the lead to land it. Report at most
400 words.
