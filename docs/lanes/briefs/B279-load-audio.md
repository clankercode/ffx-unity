# B279 load-audio: sound keeps playing through loading screens and transitions

Owner bug (2026-12-13, by message): "audio sometimes pauses during loading screens/transitions but it shouldn't (the
base game didn't)."

## What is known

- `unity/FFXUnity/Assets/FFXU/Runtime/AudioPause.cs` shares one process-wide sound pause (Unity's
  `AudioListener.pause` and the native mix's `FfxGame.SetAudioPaused`) between several holders:
  - the Esc menu (`UI/PauseView.cs`) and "Pause while minimized" (`BackgroundPower.cs`): owner-asked pauses, keep;
  - the room-load hold (`StateView3D.cs`, `LoadHoldAudio`, lane B95 `load-hold`) and the foliage reveal hold
    (`Look/Foliage/FoliageRuntime.cs`, `RevealAudio`), both through `DeferredAudioHold`: since lane B190
    `speed-fixes` (65d8eb13f) they pause sound only after 0.25 s, so any hold longer than that still silences the
    music, the ambience and voices. These are the likely cause.
- The base game never stops its sound for a load: music and ambience run on while a room or battle loads, and the
  game itself decides what fades. FFXU must do the same.
- `--load-hold-audio-delay=S` and `--rlf-music-gaps` (see `docs/dev-tools.md`) already exist for before/after checks.

## Do

1. **Reproduce and measure.** On developer saves (`docs/dev-tools.md`), log every sound pause with its holder and
   duration (`AudioPauseHolds.NativePauses` counts them) through room changes, battle start and end, the results
   screen, F7 look switches, load-anywhere (B148), saves loaded from the title, and movies to rooms. Both looks, ×1
   and ×2. Note which holder pauses sound, how long, and in which transitions.
2. **Fix the class.** No loading or transition hold pauses the sound. Holds that keep the game from running ahead
   (updates held so new scenes and voices don't start unseen) may stay, but they must not pause the mix or the
   listener. Only the owner's own pauses (Esc menu, Pause while minimized) and anything the game itself does pause
   sound. If something truly must not be heard early (a voice line during a hidden load), hold that one thing, not
   the whole mix, and say why in the report.
3. Check that the fix doesn't bring back B190's stutter (music fading out and in at battle start) and doesn't let a
   voice or a scene start before its room is shown (B95's reason for the hold).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "AudioPause|LoadHold|ResultsLoadFlash|BackgroundPower|PauseView"`
  (and any class you touch). Tests that each fail without the change: a long load hold leaves the sound playing; the
  Esc menu and minimize still pause it.
- Live: `--rlf-music-gaps` and the pause log at battle start, a room change with a long load (Remastered, first visit),
  and a save loaded mid-game: 0 sound pauses from load holds, before and after numbers in the report. A short audio
  capture or the mix's underrun count if useful.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/load-audio tools/xleft.sh sweep 7 15 27` stays exact.

## Report

`.scratch/load-audio/REPORT.md`:
- line 1 is `ready <sha>` or `blocked <sha>`;
- the holders found, the cause, the change, the pause counts before and after;
- the tests (each failing without its change), the sweep;
- an owner-check text (where to listen).

Commit it with `git add -f` (`.scratch/` is ignored), last, and stop.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "IL2CPP-safe code", "test only what you touched") and
  `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/load-audio`.
  - Developer saves only. Never use `~/.config/unity3d/` or `.scratch/owner-*` saves.
  - `--exclusive` at most 300 s, windowed only. Never touch windows on this machine's desktop.
  - Make sure the player you test is built from your head (`xleft.sh sync`).
  - Clean both boxes after: `tools/xleft.sh --host x-left clean --all`, then `--host x-boss`.
- **Processes:** never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in
  the background; wait on their exact PID and keep working. Never end your turn to wait.
- **Game data:** nothing derived from the game goes into git; logs and captures stay in `.scratch/load-audio/`.
  `upstream/`, ffx-rust and the game folder are read-only. No GPL/LGPL.
- Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`. Then `git add`, `python3 -I tools/check-privacy.py`, and commit with no attribution.
- If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
