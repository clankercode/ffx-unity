# B218 cloth-cull-root: the Free-camera cloth census fails at random

B208 `cloth-drape` follow-up 1 (`docs/lanes/BACKLOG.md`, "B194 follow-ups 1 and 3: cloth drape"). B208's Opus
reviewer ran the HD-sleeves census (`--selftest-hd-sleeves --sleeves-census`) in the Free camera at 3440×1440: it
failed in 3 of 7 runs on B208's code and in 0 of 3 runs on build 119. A diagnostic named the miss
`w012#17 m1p0 off screen`. The C# cloth culled that surface as off screen while the census counted the same character
as on screen and expected its cloth to be driven.

## Start from

`tools/wt.sh new cloth-cull-root`. The files are `Runtime/Effects/ClothView.cs` (the cull in `StepFallbacks`, about
line 681, and `SkipsOffScreen`, about line 811) and `Runtime/SelfTests/HdSleevesSelfTest.cs` (`Census()`, about line
440).

## What is known

- The reviewer's diagnostic patch, not committed:
  `/data/projects/ffx-unity/.scratch/landed/cloth-drape/review/census-miss-diagnostic.patch`. It names each
  character that was counted but not driven, with the reason.
- The cull tests `GameStateView.InPaddedFrustum(_frustum, entry.Root)`. `entry.Root` is saved in `TryFallback` when
  `_fallback` is rebuilt, which happens once per game update (`_fallback.Clear()`, about line 383). The census tests
  `Cloth.SkipsOffScreen(f.Root.Origin)` with the current root. Between game updates, Unity frames step the cloth with
  the root saved at the last update.
- A possible cause, not proven: the saved root and the current root differ near the padded box's edge, so the two
  disagree for a frame. Why B208 made it more likely, when B208 doesn't touch the cull, is part of the question. B208
  added the Burst start settle and per-part parameters, which change when a slot is (re)built.

## Do

1. **Find the real cause.** Reproduce the failure with the diagnostic, then explain it with log evidence: frame
   numbers, both roots, the padded box test, and whether it was a re-entry or a cut.
2. **Fix it for the whole class.** The cull and every reader of "is this cloth culled" must agree on the same root
   in the same frame. That includes the census, the self-tests and any cost or trace counters. Don't only loosen
   the census.
3. **Keep what B194 and B208 measured:** the cull still saves the work off screen, the re-entry still starts like a
   cut, and the cost is unchanged.

## Checks

- EditMode: a test with a root that moves across the padded box between two game updates, where the cull and the
  census agree on every frame. Add it to `ClothFallbackTests` or a new file.
- `tools/unity.sh check`, then `FFXU_HD_CENSUS_DIR=/data/projects/ffx-unity/.scratch/landed/hd-sleeves/cache/chr
  tools/unity.sh test EditMode "Cloth|ClothFallback|ClothView|ModelDetail|Hair|CameraModes"`.
- Live: the Free and Third census at 3440×1440 on x-left, 10 runs each; all must pass. Keep the logs under
  `.scratch/cloth-cull-root/`.
- Cost on x-left `--exclusive` (≤300 s), in kino07 Free: main thread, render thread and GPU (mean + p95), before and
  after.
- `tools/xleft.sh sweep 7 15 27` stays exact.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/cloth-cull-root`).
    Headless runs are already muted. `--exclusive` runs at most 300 s.
  - Developer saves only (`--devsave=N`). Never use an owner save and never open `~/.config/unity3d/`. Never touch
    windows on this machine's desktop.
  - While ffx-multiplayer holds x-boss, one FFXU player runs there at a time; use x-left then.
- **Processes:** never `pgrep -f` or `pkill -f`. Stop only the PIDs you recorded.
- **Game data:** nothing derived from the game goes into git; pictures stay in `.scratch/`. The game folder,
  `upstream/` and ffx-rust are read-only. No GPL/LGPL code.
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

1. Write `.scratch/cloth-cull-root/REPORT.md`:
   - line 1: `ready <sha>` (or `blocked <sha>`);
   - then: the cause with its evidence, the fix (file:line), the census runs (passes out of runs, before and after),
     the cost, the files changed, the tests with numbers, and the owner-check text (or "nothing to try").
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes: `tools/xleft.sh --host x-left clean --all`, then `--host x-boss`.
4. Stop.
