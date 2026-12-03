# Lane B6 `audio-movies`: the game's sound and movies in Unity, and the movie skip

Read, in order: `docs/lanes/RULES.md` (follow it throughout), `docs/superpowers/specs/2026-12-03-ffx-unity-design.md`
(sections 2a, 5, 9, 11.2), `docs/porting-godot-to-unity.md`, `docs/superpowers/plans/2026-12-03-phase-b-unity-runtime.md`
(B6), gd-ffx's `docs/architecture.md` ("Replacing music, sound effects, voice and movies (R7a)") and
`unity/FFXUnity/Assets/FFXU/Interop/README.md`. Write in English.

## Goal

The game's sound plays cleanly in the Unity player with the right volumes and latency. Its movies play (they're
drawn today only as gaps). Any movie can be skipped at once, and the intro movie follows the intro setting. The
replacement seam for music, sound effects, voice and movies works, so mods and local packs can use it later.

## What you build on

- B1: `GameAudio` (`OnAudioFilterRead` pulling `ffxu_audio_pull`; you own its quality from now on: latency,
  underruns, the queue's depth), `GameHost`, `GameSettings`, `Paths`.
- The library's media calls (`native/include/ffx_unity_media.h`): `ffxu_audio_events`, `ffxu_audio_seen`,
  `ffxu_movie_events`, `ffxu_movie_state`, `ffxu_audio_mix_level`, `ffxu_audio_holds`, `ffxu_set_movie_muted`, and
  the replacement calls; the importer's movie extraction (the `ffxu` CLI and the classic import: the game's WebM
  files go into the cache on the player's machine, never into git or a package).
- B4 owns the opening's screens and the "skip the intro" setting (default on in development builds, off in release).
  You make the movie part of the skip work; agree the call with B4 (`game-ui`) through the lead if needed.

## Scope

- **The FMOD warning**: B1's player logs an FMOD "SFX project creation error" at boot. Find out what it is (the
  core's FMOD stand-in, a missing bank, the sandbox), whether any sound is missing because of it, and fix it or
  explain why it's harmless.
- **Audio quality**: measure the latency from the game's mix to the output and underruns over a 2-minute run at
  Besaid and in a battle; target under 120 ms and no underruns at a steady frame rate. Volumes from the game's
  options (`ffxu_audio_holds`).
- **Movies**: `MovieView` (gd-ffx's `Remaster/MovieView.cs`, but it draws the game's own movie too, which gd-ffx
  never did): Unity's `VideoPlayer` playing the cached WebM (VP8/VP9; check what Unity 6.3's VideoPlayer decodes on
  Linux and Windows; if it can't play the game's codec, transcode in the importer on the player's machine to one it
  can, and record the choice), synced to the game's movie state (frame, pause, end), its sound as the game plays it,
  16:9 with bars, under the fades and messages. A movie the game opens and ends must never leave the picture stuck.
- **Movie skip** (design section 9): skip ends the movie at once through the same path the game's own end of a
  movie takes. Look at the skip research named in your spawn prompt (the FMV force-skip pitfalls) and ffx-rust's movie state
  before choosing; if the ABI lacks a safe end-the-movie call, design it, write the smallest native change
  (`native/`, path-scoped, with a test), and say so in the report.
- **Replacements** (`AudioReplacementView`, `AudioReplacements`): music, sound effects, voice and movie replacements
  registered by id, playing at the game's moments and following its fades and volumes, with the game's own silenced
  (gd-ffx's R7a). F8 toggles them for the run. These are the seams the Lua mods and local packs use (design 11.0,
  11.2); no content ships.
- **Self-checks** with gd-ffx's names where they exist: `--selftest-audio --devsave=7` (the sea effect replaced by a
  stand-in, as the reference oracle's evidence quotes), `--selftest-movie --devsave=22` (a movie plays, pauses with
  the game, ends; then skipped), and the movie part of the opening with the intro setting on and off.

Your files: `Runtime/Media/` (new), `GameAudio.cs` (yours now), `Runtime/SelfTests/` (your checks), your tests;
`native/` only for the movie skip's call, if one is needed.

## Gate

- HEAD `check` and `test` green (`FFXU_UNITY_SOURCE=head`); native tests green if you touched `native/`.
- The Linux player under Xvfb (always under `timeout`; Xvfb has no real audio device: use Unity's null output and
  check the pulled frames, the mix level and the events): `--selftest-audio` and `--selftest-movie` pass; a movie
  skip ends the movie within one frame and the game goes on (the next map or scene is shown).
- The FMOD warning explained or fixed; the latency and underrun numbers (labelled: where measured, which output).
- A picture of a movie frame drawn by Unity (`.scratch/b6/`), never committed.
- Privacy clean; nothing of the game in git.

Commit on `ffxu-dev`, path-scoped, `lane(audio-movies): ...`. Report at most 400 words.
