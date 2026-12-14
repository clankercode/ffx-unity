# B344 cutscene-skip-fast: a much faster in-engine cutscene skip, and a Skip cutscene button

Owner bug reports (copies in `.scratch/cutscene-skip-fast/reports/`, read-only; never load a `last-save/`):
- 1010 mtgz02 (build 168): "we need a better/faster way to skip the in-engine cutscenes. when skip is activated we
  could try virtually mashing confirm over and over for one. We can do that in tandem with shortening mandatory
  dialogue length (for speech lines), and running at at least 16x game speed."
- 1542 dome06 (build 175): "we should have a 'skip cutscene' button in the bottom left like for fmvs (which only
  shows up when mouse moves). that button can activate skip mode like ctrl+shift+right does. should only be visible
  for cutscenes longer than 4s."

## What we have

- `Runtime/UI/CutsceneSkip.cs` (skip mode, Ctrl+Shift+Right) and `SelfTests/CutsceneSkipSelfTest.cs`; message skip
  rules in native `msg_skip.rs` (B98); the Skip FMV button (B60, lower left, shown when the mouse moves, Settings ›
  Movies row); game speed up to ×16 (`[`/`]`); the always-1x minigame rule (B170/B177) and the cloister skip (B33,
  B321). Read the BACKLOG entries for B98, B215, B322 and B323 first: they list the skip's known edge cases.

## Do

1. **Faster skip.** While skip mode runs: game speed at least ×16 (restored exactly afterwards); confirm sent as fast
   as the game accepts it (one press per update the game can read, never a held key that a window treats as one
   press); speech lines and other waits the game lets the player advance end as soon as they may. Never answer a
   choice window or number entry for the player (`g_AtelMsgWindows` +0x1d mode bits 0x62: stop and hand back), never
   skip a battle, a save point or a name entry. Measure skip time on 3+ cutscenes before and after.
2. **Skip cutscene button**, bottom left, in the Skip FMV button's style and place rules (shown when the mouse moves,
   hidden again after the same delay; never over the FMV button), visible only in an in-engine cutscene that has run
   for 4 s; it starts the same skip mode as Ctrl+Shift+Right. A Settings row beside "Skip FMV button" to turn it off.
3. Same rule for every cutscene (fix the class): no per-room lists.

## Tests

- EditMode: speed restore, the 4 s visibility rule, the never-answer-a-choice rule (fail before where they're new).
- Live on x-left (developer saves only): 3 cutscenes skipped before/after with times; one with a choice window inside
  (it must stop there); the button shown and clicked in one. `--selftest-...` for the skip if one exists, extended.
- `tools/unity.sh check`; `tools/unity.sh test EditMode "CutsceneSkip|MsgSkip|SkipFmv|Skip"`; native checks if you
  touch native code; `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/cutscene-skip-fast tools/xleft.sh --host x-left sweep 7 15 27`
  exact.

## Report

`.scratch/cutscene-skip-fast/REPORT.md`: line 1 `ready <sha>` or `blocked <sha>`; what changed, before/after skip
times, tests, an owner-check line ("try in build NNN: …"). Commit it with `git add -f`, last.

## Rules

- Read `docs/lanes/RULES.md` first. Work only in `/data/projects/ffx-unity-wt/cutscene-skip-fast`; never edit the main
  tree, never push, never run `tools/wt.sh land`.
- Players only through `tools/xleft.sh --host x-left` with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/cutscene-skip-fast`;
  developer saves only; never `~/.config/unity3d/`; windowed or headless; clean the box afterwards.
- Nothing derived from the game goes into git. Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started.
- Long jobs run in the background; wait on their exact PID.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
