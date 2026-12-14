# B356 esc-music: background music keeps playing in the Esc menu (a setting, on by default)

Owner bug 2026-12-15: "at some point recently, bg music stopped playing when you entered esc menu. add an option
for whether bg music stops or not when the esc menu is open, default on (so music plays when in esc menu)".

## What is known

- The Esc menu (`Runtime/UI/PauseView.cs`, Open about line 852, Close about 1166) takes the shared sound hold
  `AudioPause.Hold(_audioOwner, true)` (`Runtime/AudioPause.cs`, lane B81). That pauses Unity's listener
  (`AudioListener.pause`: FFXU's own clips, e.g. replacement music) and the native mix through
  `FfxGame.SetAudioPaused` → `platform.rs` `set_paused`, which fades out the WHOLE ring over `PAUSE_FADE` and holds
  it. It has no per-bus control.
- The native mix has buses (`native/ffx-unity-core/src/buses.rs`, B24): MUSIC 0, AMBIENCE 1, VOICE 2, EFFECTS 3,
  MOVIE 4. Music and ambience run in real time by default (Settings › Audio › Music speed / Ambience speed in
  `Runtime/UserSettings.cs` line ~105 and `Runtime/UI/OptionsPanel.cs` line ~338, applied at ~1635).
- Candidate commits: 33d4a8366 (2026-12-04, "hold the game's sound in place under the Esc menu"), dd8f0c419
  (2026-12-13, lane B279 load-audio: AudioPause reworked, reserved for the Esc menu and "Pause while minimized";
  `SyncNative` now applies a hold that began before the bridge was ready). The owner says it changed "recently":
  find which change made the music stop (bisect by reading or by a live A/B on x-left) and say so in the report.

## Do

1. A Settings › Audio row "Music in the Esc menu": **Keeps playing** (default) / **Pauses**. A command-line
   override like the other audio rows (e.g. `--esc-music=play|pause`). Old settings files get the default.
2. When it keeps playing, opening the Esc menu holds voice, effects and movie (as now) but **not** music or
   ambience, in the native mix and for FFXU's own clips (replacement music must keep playing; one-shot FFXU sounds
   still pause). Fix it in the shared path, not just in PauseView: a per-bus pause mask in the native core
   (`set_paused` with the bus set that holds, or a per-bus hold in `buses.rs`), one FFI call, and `AudioPauseHolds`
   knowing which buses each holder holds. No click or step: the held buses fade as now; music never dips.
3. "Pause while minimized" (`Runtime/BackgroundPower.cs`) still pauses everything. Both holds at once: everything
   paused; releasing the minimize hold while the Esc menu is still open brings music back only.
4. A movie under the Esc menu: the movie bus still holds (picture and sound stay in step, B18).
5. Game speed above ×1 and the Music speed "At game speed" setting: music still plays at the rate it played before
   the menu opened; nothing else in the stretched buses moves under the menu.

## Tests that fail first

- Native: the mask holds only the chosen buses; toggling mid-fade has no step; all-bus pause is unchanged.
- EditMode (`AudioPauseTests` and new ones): setting default, Esc hold with keep-playing pauses non-music only,
  minimize hold pauses all, overlap of the two, settings round-trip and the command-line override.

## Checks

- `tools/native.sh clippy`, `tools/native.sh test linux`, `tools/unity.sh check`,
  `tools/unity.sh test EditMode "AudioPause|BackgroundPower|PauseView|OptionsPanel|UserSettings|Buses"`.
- Live on x-left (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/esc-music`, developer saves only, with `--audio`): in a
  field room with music, open the Esc menu for 5 s and measure the output level per bus (or the whole output)
  before, during and after, for both settings; and once with a voice line or effect playing. Report the levels.
  Transcribe-check any passage you call "music" or "speech" (RULES). Minimized + Pause while minimized: silent.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/esc-music tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Report

`.scratch/esc-music/REPORT.md`: line 1 `ready <sha>` or `blocked <sha>`; which change made the music stop and why;
what holds under each setting; tests (fail before / pass after); live levels; an owner-check line. Commit it last
with `git add -f`.
