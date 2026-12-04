# Proposed ffx-sound/ffx-host change: the mix one bus at a time

`ffx-sound-mix-buses.patch` applies to the pinned ffx-rust revision (`0bdfabe`), after
`ffx-host-resource-leak.patch`. Written by lane B24 (audio-buses), 2026-12-05. FFXU carries it
(`carried-patches.txt`); no change has been applied to the submodule. Whether to offer it upstream is
the owner's call.

## Why

ffx-rust's mixer sums every voice into one stereo block per update: music, story voices, battle
shouts, sound effects, ambience loops and the movie's stream. A frontend that plays the game faster
than real time (FFXU's game speed) can then only treat the whole mix one way. Time-stretching the
whole block (FFXU's B18 slice 2) keeps the dialogue's pitch, but it also speeds up the music, and dense
music is the hardest signal for a stretch. The fix is to give the platform one buffer per kind of
sound, before the sum.

## What the patch does

- **`ffx_sound::mixer::Bus`**: `Music`, `Ambience`, `Voice`, `Effects`, `Movie`. A new field,
  `Voice::bus`, defaults to `Effects`. The mixer itself ignores it.
- **Tagging, in `replay::Engine`.** A project's bus comes from the folder the game loads it from:
  - `music/` and `music_ps2/` are music;
  - `voice/` is voice;
  - the rest are effects.

  The Shout bank's subsounds (`System::playSound`) are voice. An SFX event of the `loop` group whose
  wave loops is ambience. That is the game's own loop test: `SfxEvent_isPlaying` asks for a channel
  that loops forever, and under ffx-rust that is exactly a `loop`-group event with a looping layer
  (ffx-rust's `Engine::looping` already answers `Channel::getLoopCount` that way). The `loop`
  group's one-shot events (37 of the 984 `loop` events in the US data) and every `nonloop` event stay effects. ffx-wasm's ambient lane found the
  same rule necessary in a battle: of 193 SE with a looping channel, 159 were really one-shots by the
  game's test.
- **`Engine::update_buses(&[usize; Bus::COUNT])`** mixes one update into `Engine::buses`, one buffer
  per bus, with `frames[b]` frames for bus `b`. It reuses its buffers, so nothing allocates per update.
  - With every count the same, the buses sum to `update_frames`'s block, up to the order of the float
    additions (tested to 1e-6), and the end callbacks fall in the same updates.
  - A bus given fewer frames advances its voices less. A bus played in real time at a faster game
    speed gets `1600 / rate` frames.
- **`Platform::audio_plan` and `Platform::audio_push_buses`** are new trait methods with defaults:
  `None`, and the buses summed into `audio_push`. A platform that returns `Some(plan)` from
  `audio_plan` makes the feeder call `update_buses(plan)`, mix the movie's stream into `Bus::Movie`'s
  buffer, and hand all five buffers to `audio_push_buses`. Every existing platform, the capture path
  (`--audio-wav`) and the audio gate's sample-for-sample replays are untouched.

Changed: `crates/ffx-sound/src/mixer.rs` (+33), `crates/ffx-sound/src/replay.rs` (+182, of which
109 are tests), `crates/ffx-host/src/platform.rs` (+23), `crates/ffx-host/src/audio.rs` (+32).

## Tests

`replay::bus_tests` (3 tests):
- projects and events take their buses;
- the buses at one count sum to the single mix over four updates, with a voice ending in them and the
  same callbacks;
- a shorter bus advances its voices that much less.

With the patch applied (and the resource-leak patch before it):
- `cargo test -p ffx-sound -p ffx-host --no-default-features`: 177 passed, 0 failed (ffx-host 157,
  ffx-sound 6 + 2 game-data, the rest integration tests);
- `cargo clippy -p ffx-sound -p ffx-host --all-targets -- -D warnings`: clean.

The same lane added one line to the carried resource-leak patch: an
`#[allow(clippy::many_single_char_names)]` on its test `freed_blocks_serve_requests_of_other_sizes`
(`imports.rs`), whose blocks `a`..`e` tripped the lint on the current toolchain. FFXU's gate
(`tools/native.sh clippy`) lints `ffx-unity-core` only, so this was the only clippy error in the
patched crates.

## Dropping it

Drop it when upstream has an equivalent: per-voice bus tags and a per-bus mix entry point the platform
can drive. FFXU's `native/ffx-unity-core/src/buses.rs` and `AudioQueue::plan`/`push_buses` are the only
users. Without the patch they won't compile, so remove them together, and B18 slice 2's whole-mix
stretch (`AudioQueue::push`) takes over again.
