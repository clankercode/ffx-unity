land with follow-ups
reviewed head 59539bd58

# B470 audio-volumes: review (Opus, high)

The lane was reported ready at `9f6c8a103` (fix `0c8612e48`). The review adds one commit, `59539bd58`, a fix to the
live check. Nothing in the product code needed a change.

## Findings

1. **Threads and data races: OK.**
   - Each bus level is one `AtomicU32` holding the cut (100 − percent). The main thread writes it with Release
     (`AudioQueue::set_level`); the audio thread reads it with Acquire (`bus_levels`). It can't tear.
   - `fill_at` still takes the ring with `try_lock`, as before B470. It takes no new lock and allocates nothing; the
     ramp state is a per-ring `Option<f32>`.
   - `media::set_volume` drops the audio mutex before it calls `set_level`, so no lock is nested.
   - `ffxu_audio_set_buses` → `levels_mode_changed()` only re-sends the game's level commands. A race with the audio
     thread can at most give one block at the old level.
2. **Double or missing scaling: OK in bus mode.**
   - In bus mode the game's own 0x43-0x45 commands are given 100 (`game_levels_in`), and FFXU's mix applies the
     player's level once per bus.
   - Whole-mix mode applies no FFXU level and keeps the game's levels, as before.
   - The movie bus is `None` (Master only). That is right: the movie stream is mixed apart (`m.mix(movie)`) and never
     went through FMOD's category levels.
   - Replacement tracks: `AudioReplacementView` uses the player's levels (`PlayerLevels`) in place of the game's, and
     the master comes from the AudioListener. Nothing is scaled twice.
   - Gap (follow-up 1): see the mode switch below.
3. **Save and settings: OK.**
   - The game's own level commands only write the FMOD object fields (`+0x18..+0x24`), never the save or config
     bytes.
   - Replacing the game's arguments for 0x42-0x45 predates B470. The game's options menu and saves keep what the game
     wrote.
4. **Ramp and mute: OK.**
   - `gain_toward` snaps to the exact target, so 0 and mute give 0.0 exactly. There is no residue and no denormal tail.
   - A full swing takes 240 frames (5 ms), so there is no click.
   - A change during a ramp starts from the stored `ring.gain`, not from the old target.
   - Live: Music 0 and muted measured `0.00000` (mean and max) in every phase of all three runs.
5. **Census test: OK.**
   - Without the game data it skips cleanly through `test_support::game_dir`, which records a SKIP.
   - With the data it parses 1,260 FEV projects and checks every sound against the slider it names: music 89+89,
     ambience 1,894, loop one-shots 74, nonloop effects 13,104, voice 18,112.
   - Gap (follow-up 2): its `bus_of` is a copy of upstream's private `project_bus`/`event_bus`, not a call to them.
6. **Battle: the lane's live check could not reach a battle.**
   - Before the fix, `--battle=F,G,N` alone starts no battle; only self-tests that ask for one read it.
   - The first battle run, devsave 12 `--battle=34,0,0` (`.scratch/xleft/20261216-212753-3461428.log`), stayed in
     the field room slik04. It stalled for 120 s "waiting for audible music": the room had player control but no
     music above 0.002.
   - Fixed in `59539bd58`: the live check now asks for the battle once the field has control, then waits for the
     battle's music (`World.Battle`).
   - After the fix, Garuda (devsave 7 `--battle=8,0,4`, bsil05_50) passes. Music 0 and muted are silent in the menu
     and in play, while effects and voice still play.
7. **Cost:** there is no counter for the audio thread's mix time, so before and after can't be measured. The added
   work is one atomic load per bus per block and one multiply per sample, plus a compare per frame for the ramp.

## Fixes

- `59539bd58` lane(audio-volumes) review: the live check asks for `--battle` itself, so battle music is checked.
  - Test first: `AudioVolumesTests.TheLiveCheckReadsTheBattleItAsksFor` failed to compile (`'AudioVolumesTest' does
    not contain a definition for 'ParseBattle'`); it passes after the fix (4/4).
  - `docs/dev-tools.md` gives the battle run command.

## Checks

- Native clippy (`tools/native.sh`): 0 warnings, `Finished`.
- Native full core test:
  `test result: ok. 918 passed; 0 failed; 2 ignored; 0 measured; 0 filtered out; finished in 65.68s`;
  `native test: 0 game-gated tests skipped (game folder present)`. The 6 new B470 tests pass.
- Native build + install: `Installed .../libffx_unity_core.so, built at 9f6c8a103`. The strings check finds
  `audio_bus_level_heard`.
- `tools/unity.sh check`: `FFXU compile ok` (at 9f6c8a103 and again at 59539bd58).
- `tools/unity.sh test EditMode "Audio|Options|Settings|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`:
  `total="282" passed="281" failed="0" skipped="1"` (at 9f6c8a103).
- After the fix, `tools/unity.sh test EditMode "AudioVolumes"`: `total="4" passed="4" failed="0"`.
- Player: `FFXU build linux64: Succeeded (0 errors)`.
- Live runs, x-left GPU, `--audio`, developer saves only, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/audio-volumes-review`:
  - Field, devsave 73, map 198 (the lane's run, `20261216-205205-2151555.log`): PASS.
  - Cutscene, devsave 22, map 267 (the lane's run, `20261216-205916-2608390.log`): PASS. The pre-fix run
    `20261216-204520-1806530.log` fails, which confirms the bug.
  - Battle, devsave 7 `--battle=8,0,4`, map 70 / bsil05_50 (this review, `20261216-213612-3710683.log`):
    `ffx audio-volumes: PASS: menu full=0.05868 0=0.00000 muted=0.00000 back=0.06602; play full=0.05816 0=0.00000 muted=0.00000 back=0.03816`.
    log-scan ok (0 exception/error lines). GPU others 12.3% on average.

## Follow-ups

From the review:

1. **Mode switch.**
   - Switching between bus mode and whole-mix mode leaves the levels unscaled or scaled twice until the game's next
     level update: `levels_mode_changed` re-sends the commands, but the whole-mix path applies no FFXU level.
   - Only the self-test flag `--media-whole-mix` switches modes today, so players never see it.
   - Fix: apply the player level in the whole-mix path too, or force the FMOD levels at once on the switch.
2. **Census copy.** The census's `bus_of` copies upstream's private `ffx_sound::replay::project_bus`/`event_bus`, so
   the two can drift. Make them public in the carried patch and call them.
3. **Virtual clock.**
   - With `FFXU_VIRTUAL_CLOCK=1` or world-audit, `event_system_update` pushes the whole mix (`audio_push`) while
     `buses::enabled()` stays true, so the sliders have no effect there.
   - This is dev only. Fix: gate bus mode on the real clock, or have the virtual-clock push use `push_buses`.
4. **Cost counter.** There is no mix-time counter for the audio thread. Add one (for example the mean and p99 of
   `fill_at`) before the next mixer change.

Kept from the lane's report:

5. Battle not checked live by the lane. Done in this review: Garuda PASS.
6. Map 334 (mihn02) not run itself. The cutscene run on map 267 covers the same path (a cutscene with no control).
7. Headless runs (x-boss or x-left) always pass `--mute`, so audio self-tests must be GPU x-left runs (noted in
   docs/dev-tools.md).
8. `audio_bus_level_out` is a misleading name now that `audio_bus_level_heard` exists; rename it later if tools allow.

## Owner check

In a build, open Esc › Settings during field play (e.g. Besaid) and move the Music slider to 0, then mute Music.
The music should go silent at once while the menu is still open, and come back when you raise it or unmute.
Do the same during a cutscene (e.g. Mi'ihen) and in a battle, and try Voice and Sound effects too. Each one should
change only its own sounds, at once.
