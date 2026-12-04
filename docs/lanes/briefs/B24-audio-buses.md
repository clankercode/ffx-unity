# Lane B24 `audio-buses`: music and ambience at 1×, the rest at game speed, with a better stretch

Read `docs/lanes/RULES.md` first; its rules apply here.

## Why

The owner, 2026-12-05, after B18 slice 2:
- **Dialogue at game speed sounds good.**
- **The background music is sped up too, and it shouldn't be.** Music and ambience should play at 1×. A setting
  should let players choose.
- **FMOD-style speed and pitch controls are bad and create artifacts.** Use a better, more modern approach.

## What the lead found

**Why the music speeds up.**
- ffx-rust's mixer sums every voice into one stereo block per update. That covers music, story voices, battle
  shouts, sound effects, ambience loops and the stock movie's sound.
  - The code: `ffx_sound::replay::Engine::update_frames`, called from `ffx_host::audio::mix_block`.
  - Read it in the patched copy under `.build/ffx-rust-patched/`; `upstream/` is read-only.
- The feeder pushes that block to `AudioQueue::push` (`native/ffx-unity-core/src/platform.rs`). Slice 2's WSOLA
  (`src/stretch.rs`) stretches the whole block there.
- So the music can't stay at 1× until the mix is split into buses before the stretch.

**FMOD's pitch shifter isn't used anywhere in FFXU.**
- The artifacts come from FFXU's own stretch working on the full mix. Dense music is the hardest signal for it
  (transient smear, warble).
- **Unity's audio is FMOD underneath.** `AudioSource.pitch`, AudioMixer pitch and the Pitch Shifter effect bring
  the same artifacts back. Don't use any of them.

**How to tell the sounds apart.** The game names its projects by folder.
- **Music:** `Music/ffx_music.fev` and the PS2 set `Music_PS2/`.
- **Voices:** `Voice/US|JP/<project>.fev`; battle shouts come through `System::playSound` on the Shout bank.
- **Sound effects:** `SFX/US|JP/%04d.fev`, each with a `nonloop` group and a `loop` group. The `loop` group is the
  game's own loop map (`%04d_loop.txt`).
- Details: the ffx-rust copy's `docs/formats/audio-platform.md`, the `EventSystem::load` and `getGroup` rows.

**What the browser port (ffx-wasm) learned.** Read these before designing. They are in ffx-wasm's lane folders;
the lead gives the paths.
- Lane `fmvscrub`, `docs/AUDIO-TIMESCALE.md`. ffx-wasm uses one WSOLA per bus (sfx, voice, movie) and keeps music
  out of every sped bus. A blind test picked it 4/4 over FMOD's pitch shift.
- Lane `ambient`, `DECISIONS.md`. "Looping" there means exactly what the game's fast-forward mute spares, not
  every channel with an infinite loop count. In a battle, 159 of 193 sound effects with a looping channel were
  really one-shots.
- Lane `fmodstall`, `PITCH-RESEARCH.md`. Do the processing tempo-only, on each source before the final mix;
  processing after the master changes the music.
- `/data/projects/ff33/research/ffx/2026-12-04-audio-speedup.md`, "Rate rules to carry over" and the per-bus
  lifetime checklist.

**What slice 2 compared.** Offline, it compared Sonic-style WSOLA with Signalsmith Stretch (MIT). Its "speech"
passage had no speech in it, so that comparison doesn't settle anything. The `TimeStretch` trait in `stretch.rs` is
the seam for swapping algorithms.

## What to build (in this order; ask the lead to land each part when it's green)

1. **Buses out of the mixer.**
   - Write a small carried patch to ffx-rust (`docs/upstream/` and `carried-patches.txt`, applied by
     `tools/ffx-rust-source.sh`). Tag each voice with its bus when it starts: music, ambience, voice, effects. The
     movie's stream is its own bus. The mixer then hands the platform one buffer per bus.
   - Keep the patch small and upstreamable, and add a write-up beside it. The owner decides on upstreaming; no PRs.
   - **Ambience** is a sound-effect event the game itself treats as a loop: the `loop` group, or the rule the
     game's `SfxEvent_isPlaying` uses. Decide which by checking a battle (its sound effects must stay sped) and at
     least one room with ambient loops.
   - **At 1× the output must not change:** the buses must sum to today's mix, sample for sample or within float
     rounding. ffx-rust's own sound tests must still pass with the patch.
2. **Real time for music and ambience.**
   - Music and ambience voices advance on the wall clock: `BLOCK / rate` frames per game block, with the fraction
     carried over. They are never stretched.
   - The stretched buses go through one stretcher each, with no reset on every one-shot start (ffx-wasm's rule).
   - Line the 1× buses up with the stretcher's delay before summing.
   - Keep these working:
     - the end callbacks of music voices, so jingles and fanfares still end and the game goes on;
     - pause with Esc, as slice 2 holds it;
     - the per-kind volume levels;
     - joins at every rate change, without clicks;
     - the movie bus as slice 3 leaves it (cap ×2).
   - A movie's own soundtrack has its music baked in, so it stays at the movie's speed. Say so in the setting's
     help text.
3. **The setting.** Two rows on Settings > Audio: "Music speed" and "Ambience speed", each Normal (1×, the default)
   or Game speed.
   - They apply live and persist in `UserSettings`.
   - Add a command-line override for tests.
   - Owner replacement music (`AudioReplacementView`) also plays at 1×, never through Unity pitch.
4. **A better stretch for the sped buses.** Compare slice 2's WSOLA with Signalsmith Stretch, MIT, through the
   `signalsmith-stretch` crate or a Rust port.
   - Run both on the voice bus, the effects bus and a movie, at ×1.5 and ×2.
   - Use passages whose content a speech recogniser has confirmed (`transcript-check` rule). Confirmed so far:
     dialogue `ill_us` 0–12 s, music `bmb_us` 0–10 s.
   - Choose per bus by listening artefacts (phasiness, transient smear, warble) and by measured figures. Keep the
     clips in `.scratch/b24/` for the owner.
   - The licence must be MIT, Apache-2.0, BSD or zlib: no GPL, LGPL or MPL (Rubber Band, SoundTouch and Bungee are
     out). The code must build for every target `tools/native.sh` builds.

## Checks

- **Music really at 1×:** at game speed ×2 and ×4, the music bus advances 48,000 ± 0.5% frames per wall second,
  and a pitch check on a captured music passage reads 1.00. Ambience likewise, in a room with loops.
- **Dialogue and effects at game speed:** their tempo matches the game's rate, and their pitch reads 1.00.
- **A/B clips** at ×1, ×1.5 and ×2 in the field and in a battle, old whole-mix against new buses. 60 fps if
  there's picture.
- **Self-checks that fail** in about 5 s when stuck:
  - music is sped while its setting is Normal;
  - a bus goes silent while it has voices;
  - the 1× sum differs from the single mix.
- **Native tests** for:
  - bus tagging;
  - the wall-clock advance with its fraction;
  - the joins at rate changes;
  - the 1× sum.
- **Cost:** stretch time per block on the feeder thread, every bus together; no allocation per block; added
  latency under 30 ms, or the picture clock accounts for it. The game stays over 100 fps.
- **x-left runs** with their GPU lines (shared lock; `--exclusive` only for the cost run, at most 300 s). Sweep
  only saves your change can touch.
- **Gates:** native tests, clippy, EditMode tests, the Unity check, a Linux build and the privacy check.

## Files

- **You own:**
  - the new ffx-rust carried patch and its write-up;
  - the bus split and the per-bus stretch in `native/ffx-unity-core` (`stretch.rs`, `AudioQueue` in
    `platform.rs`, a new `buses.rs` if it helps);
  - the Settings rows;
  - your self-checks and tests.
- **Small, named changes allowed in:** `media.rs` (volumes, movie stream), the ABI header and `NativeMethods.cs`,
  `UserSettings.cs`, `UI/OptionsPanel.cs`.
- **Coordinate:** `movie-speed` (B18 slice 3) is about to land changes in `media.rs`, `game.rs` and
  `MovieView.cs`. Merge `ffxu-dev` once it lands, and don't change its movie clock.

Commit in your worktree as `lane(audio-buses): ...`. Before "ready", run a review-and-fix pass with an independent
Opus reviewer at effort high or medium (never xhigh). Report only at milestones, in at most 400 words.
