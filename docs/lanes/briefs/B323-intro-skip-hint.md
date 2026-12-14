# B323 intro-skip-hint: a polished "press to skip" hint in the intro sequence

Owner request (2026-12-14): "when we are in the intro sequence, eg starting up the game or after game over / soft
reset, we should have a nice skip hint if the user presses a button that isn't skip."

## Where things are

- **Start-up:**
  - `Runtime/UI/OpeningView.cs`: the boot curtain, the project logo map `0x15c` and the memochek Start tap.
  - `Runtime/Media/MovieView.cs`: the logo and opening movies; `SkipsOpeningMovie`, `--skip-intro`.
  - The "Skip intro" setting: `UserSettings.SkipIntro`, `OptionsPanel.SkipIntro`.
- **Skipping today:**
  - the Skip FMV button (`SkipFmvButton`, B60);
  - the cutscene skip (`Runtime/UI/CutsceneSkip.cs`, `PauseView`);
  - the configurable skip key (`FfxuAction`, B54 controls).
  Find which input skips each intro phase today: logo movies, the opening FMV, the title's attract/demo, and the
  movies after a game over or soft reset.
- **A reference that already has this:** the `exe-wasm-conversion-ffx-test` session (another project on this
  machine) has an intro skip hint. The lead has asked it how it works: which state marks the intro, which inputs
  show the hint, and pitfalls. When its answer arrives the lead writes it to
  `.scratch/intro-skip-hint/WASM-NOTES.md` in this worktree and tells you. Use it for the detection rules and
  pitfalls, but build the hint with our own UI. Don't wait for it: start from our code, and fold the notes in when
  they land.

## Do

1. **Map the intro phases.** Every phase from launch to the title menu, and from a game over and a soft reset back
   to the title. For each phase, write down:
   - what state marks it (map, movie, flags);
   - what skips it today, if anything;
   - what a non-skip press does now.
   Put the table in `.scratch/intro-skip-hint/PHASES.md`.
2. **The hint.** When the player presses a button or key that doesn't skip, during a phase that can be skipped,
   show a polished hint naming the real skip input, e.g. "Press Esc to skip" or the pad glyph.
   - Use the player's current binding and device (keyboard or pad glyphs as the rest of FFXU's UI does).
   - It fades in quickly, stays a few seconds, and fades out. Pressing again refreshes it rather than stacking.
   - Place it clear of subtitles and the Skip FMV button.
   - Both looks; any window size; it never appears when nothing can be skipped.
   - Presses that show the hint must not leak into the game, for example into the title menu once it appears.
   - The mouse: if a click doesn't skip, show the hint too, or point at the Skip FMV button.
3. **Make the skip work wherever the hint promises it.** If a phase has no skip today, either add one (using the
   game's own path, as the opening does) or show no hint there, and say which in the report.
4. Keep it cheap: no per-frame strings or allocations once built (`AllocCounter`).

## Tests

- EditMode tests for the phase rule (skippable or not), the input rule (which presses show the hint, which skip),
  and the hint's timing. Each fails without its change.
- A live self-test `--selftest-intro-skip-hint`:
  - from a cold start (no `--skip-intro`), press a non-skip key during the logos, check that the hint shows, press
    skip, and check that the phase ends;
  - repeat after a soft reset or game over from a developer save, if one reaches it quickly; otherwise say why not.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Opening|Movie|SkipFmv|CutsceneSkip|IntroSkip|Controls|Pause"`.
- Live on x-left from your own build:
  - the self-test PASS in both looks;
  - stills of the hint (keyboard and pad) in `.scratch/intro-skip-hint/`.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/intro-skip-hint tools/xleft.sh --host x-left sweep 7 15 27` stays exact.

## Report

Write `.scratch/intro-skip-hint/REPORT.md`:
- line 1: `ready <sha>` or `blocked <sha>`;
- the phase table;
- what shows the hint and what skips;
- pictures (paths);
- cost, tests, sweep and follow-ups;
- an owner-check line ("try in build NNN: …").

Commit it with `git add -f`, last, and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Work only in `/data/projects/ffx-unity-wt/intro-skip-hint`. Never edit the main tree, never push, never run
  `tools/wt.sh land`.
- Other projects (the wasm one, ffx-rust, `upstream/`) are read-only. Never message other sessions yourself; the
  lead relays.
- **Players:**
  - Only through `tools/xleft.sh`, with `--host x-left` and `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/intro-skip-hint`.
  - Developer saves only; never `.scratch/owner-*` saves or `~/.config/unity3d/`.
  - `--exclusive` at most 300 s, windowed. Never touch windows on this machine's desktop.
  - Clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git: no screenshots or clips.
- **Processes:**
  - Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started.
  - Long jobs run in the background; wait on their exact PID and keep working. Never end your turn to wait.
  - A progress build may hold the build lock: queue behind it.
- **Before each commit:**
  - restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`;
  - then `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
- Commit each working step. If `ffxu-dev` moves, merge it (keep both sides).
