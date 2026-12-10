# B213 selftest-fixes: self-test stalls and skips that waste lane time

Three self-test faults from reviews (`docs/lanes/BACKLOG.md`), each a test-harness bug, not a game bug:

1. **Cutscene skip stall check** (re-review of eb99f9f): `Runtime/SelfTests/CutsceneSkipSelfTest.cs:119` hashes
   `World.EventFrame` into its progress key. EventFrame goes up every update while an event runs, so a dialogue box
   that never advances still looks like progress; the 5 s stall check misses it and only the 180 s timeout fires.
   Hash the event's id and the message/choice state instead, so a stuck box fails in 5 s.
2. **Multipart self-test on scripted tutorial battles** (B92 follow-up): `--selftest-multipart`
   (`Runtime/UI/Battle/MultipartBattleSelfTest.cs`) should skip scripted tutorial battles (Garuda 8,0,4) with a clear
   message, not run into a timeout.
3. **`--selftest-ux --devsave=7` stalls at the save-sphere choice** on hidden x-boss (B98 follow-up; Fast and Classic
   alike). Find why the choice is never answered and fix the self-test (or the input path, if it's a real bug).

Also, if quick: B98's `MessageSkip.DecidePress` / `EffectiveLock*` / `WindowKind` are used only by `MsgSkipTests`, so
the tests check copies of the rule. Route the live code through them (same behaviour, one rule).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "CutsceneSkip|Multipart|MsgSkip|MessageSkip|SelfTest"`.
- Live: each self-test once before and after (cutscene skip on a save with dialogue, `--selftest-multipart
  --battle=8,0,4`, `--selftest-ux --devsave=7` on x-boss hidden): before fails/stalls, after passes or skips cleanly
  with the message. `tools/xleft.sh sweep 7 15 27` stays exact.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **Pictures:** don't open image files yourself. Judge results from logs, self-test lines, numbers and tests. If a
  picture must be judged, say so in the report and the lead will have it looked at.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/selftest-fixes`).
    Headless runs are already muted. `--exclusive` runs at most 300 s.
  - Developer saves only (`--devsave=N`). Never use an owner save and never open `~/.config/unity3d/`. Never touch
    windows on this machine's desktop.
  - While ffx-multiplayer holds x-boss, one FFXU player runs there at a time; use x-left then.
- **Processes:** never `pgrep -f` or `pkill -f`. Stop only the PIDs you recorded.
- **Game data:** nothing derived from the game goes into git. The game folder, `upstream/` and ffx-rust are
  read-only. No GPL/LGPL code.
- **The machine:** one Unity job at a time; check `free -g` first and wait while under 10 GB. Code must be
  IL2CPP-safe. `tools/unity.sh` takes one machine-wide lock: never launch or close the Unity editor directly.
- **Commits:**
  - Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
    `unity/FFXUnity/Packages/`.
  - Then git add, `python3 -I tools/check-privacy.py`, and commit, with no attribution.
  - Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background, wait on their exact PID, and keep working. Don't end
  your turn to wait.

## When done

1. Write `.scratch/selftest-fixes/REPORT.md`:
   - line 1: `ready <sha>` (or `blocked <sha>`);
   - then each cause and fix (file:line), the evidence paths in `.scratch/`, the checks with numbers, the cost
     (main-thread work, render thread, GPU: mean + p95) where it applies, and the owner-check text (or "nothing to
     try").
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes: `tools/xleft.sh --host x-left clean --all`, then `--host x-boss`.
4. Stop.
