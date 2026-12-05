# Lane B34 `focus-audio`: the Background volume setting does nothing

Read `docs/lanes/RULES.md` first; its rules apply here.

## Why

The owner, 2026-12-05 (build 036): "bug: background audio setting doesn't work. game not able to tell when it's
focused or not?"

Settings › Audio › "Background volume" is the share of the volume kept while FFXU's window doesn't have the focus.
The owner's saved settings have Master 0.406 and Background 0.135. With those, the sound should drop to about 5%
when another window is focused, but the owner hears no change.

## What the lead found (not yet the cause)

- **Focus is detected.** The owner's player log for build 036 has 15 pairs of `ffx: focus lost` and
  `ffx: focus gained` lines (`GameHost.OnApplicationFocus`, `Application.isFocused` False and then True), each at
  the moment the owner switched windows.
- **The code that should apply it looks right when read.** `GameHost.SetFocused` raises
  `GameHost.FocusChanged`, which `OptionsPanel` subscribes to in `ApplyBeforeFirstFrame` (`OnFocus`). That calls
  `ApplyAudio(UserSettings.Effective())`, which sets
  `AudioListener.volume = master * (_focused ? 1 : background)`.
- **Every sound should follow it.** The game's mix comes from `GameAudio` (an `OnAudioFilterRead` source on the
  GameHost object), the Boot scene has one `AudioListener` (Main Camera), and no source sets
  `ignoreListenerVolume`. `ProjectSettings` has `runInBackground: 1`.
- **Not yet checked live:**
  - whether `OnFocus` runs at all in the player;
  - whether something sets `AudioListener.volume` back afterwards (`AudioPolicy.Apply` sets it once, at
    BeforeSceneLoad);
  - whether Unity's `AudioListener.volume` affects an `OnAudioFilterRead`-only source on Linux. It may be applied
    before the filter callback, so the filter's own output isn't scaled. That's a known Unity gotcha to verify, and
    it fits "nothing changes".
  - Movies and replacement tracks use AudioSources with clips, which `AudioListener.volume` does scale.
- `AudioListener.pause` (the Esc menu) is a separate path; `FfxGame.SetAudioPaused` holds the game's mix there
  for the same reason.

## What to do

1. **Find the cause with a measurement, not by reading.** On the test box (`tools/xleft.sh`, x-left only), with
   `--audio` and a short self-check or a small probe flag, feed focus lost and gained to `GameHost.SetFocused` (or
   the real focus event if the box has a window manager). Measure the level of what actually leaves Unity. For
   example, read back the output with `AudioListener.GetOutputData`, or log the RMS of `GameAudio`'s
   `OnAudioFilterRead` output after the listener's scaling. Do this with Background at 0.135 and with it at 1.
   Write down which path ignores the listener volume.
2. **Fix it at the one place that covers every sound.** If the listener volume doesn't scale the filter source,
   apply Master × (focused ? 1 : Background) inside `GameAudio`'s filter, as a gain read lock-free (for example a
   `Volatile` float set from `ApplyAudio`). Don't double-scale the clip sources (movies, replacements) that the
   listener already scales. Ease the change over about 0.1 s so focus switches don't click. Keep `AudioPolicy`'s
   muted runs silent.
3. **Master too.** If Master has the same problem, the same fix covers it. Check Master and Mute Master (the owner's
   Master is 0.406).
4. **Tests:** EditMode for the gain rule (focused or not, mute, Background 0 and 1, Master), and for the easing
   reaching its target.
5. **Live proof:** a run on x-left showing the measured output level drop to Background's share when focus is lost
   and come back when gained, for the game's mix and for a movie or replacement track if one is reachable quickly.
   Log the numbers.

## Checks

- Gates: `tools/unity.sh check`, `tools/unity.sh test` (0 failed), and native ones if you touch native code.
- The 3-save sweep (7, 15, 27) stays exact (`tools/xleft.sh sweep 7 15 27`).

## Files you own

`Runtime/GameAudio.cs`, the audio part of `Runtime/UI/OptionsPanel.cs` (`ApplyAudio`, `OnFocus`),
`Runtime/AudioPolicy.cs` if needed, and your tests. Unity re-saves settings assets during checks: restore them
before committing (RULES).

## When done

Commit on `lane/focus-audio`, then message the lead "ready focus-audio <sha>" with: the cause (with the measurement
that showed it), the fix, the checks with their numbers, and the live levels.
