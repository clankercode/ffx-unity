# Lane B135 `selftest-fails`: the self-checks that fail or never finish on healthy builds

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree). Note "Fix the class, not the
  instance", the 5 s stall rule, and "Test only what you touched".
- `docs/lanes/BACKLOG.md`: the B128 done-note under "The other self-checks that press still wait for their timeout"
  (left item (a)), the B98 line under "Follow-ups from reviews landed 2026-12-06 evening", and the B132 landed note
  under "An animation layer that survives model replacement" (follow-up (a)).
- `.scratch/landed/selftest-stall/REVIEW.md` and `.scratch/landed/anim-layer-spec/REVIEW.md` (main tree) for the
  runs that failed.
- The code, under `unity/FFXUnity/Assets/FFXU/Runtime/SelfTests/`: `SelfTestProgress.cs` (B128's stall rule),
  `UiSelfTest.cs` (`--selftest-menu`, `--selftest-ux`; its `Tap` and the native key tap it calls) and
  `PoseSelfTest.cs` (`--selftest-pose`); and the battle bench (`--battle=`).

Write in English. One commit per step (or more).

## The problem

Several self-checks fail, or run to their limit, on builds that play fine. Each one is noise in lanes and reviews
and hides real failures. Known cases:

1. `--selftest-menu` fails 3/3 on x-left at phase 2: the Down tap is never acted on (the cursor stays at 0 for 90 s
   with the menu shown and focus true); it passes on x-boss. It predates B128.
2. `--selftest-ux --devsave=7` stalls at the save-sphere choice on hidden x-boss (Fast and Classic alike), the same
   family as (1) (B98).
3. The Echuilles battle bench (save 9, `--battle=9,1,0`) fails with "scene did not become ready".
4. `--selftest-pose` on saves 7 and 22 runs to its 150 s limit on x-boss (save 9 passes).

## What to do

1. **Find the shared cause first.** (1) and (2) are both injected taps that the game never acts on. Find why: focus
   or input-device state on that box, the tap's length against the game's polling at the box's frame rate, the tap
   landing during a fade or before the menu takes input, or the window manager. Fix it once in the tap path so
   every self-check that presses gets it (not a per-test wait), and prove it on both boxes.
2. **(3) and (4)**: find why each one never reaches its ready or done state, and fix the cause (the test, or a real
   bug it found: say which). If a save or battle can't work as a bench (a scripted battle, a cutscene), make the
   test say so at once with a clear message, as B92's follow-up asks for `--selftest-multipart`.
3. **A census of the rest.** Run every self-test the release, the sweep and the lane briefs use once on x-left and
   once on hidden x-boss (in batches; `tools/xleft.sh`), and list each one's result and time. Fix any other failures
   of the same kind; list the ones that are real bugs elsewhere for the BACKLOG.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode '<your filter>'` for what you touch. If you change shared
  input or `SelfTestProgress` code, run the full EditMode suite once.
- `--selftest-menu` and `--selftest-ux --devsave=7` PASS 3/3 on x-left and 3/3 on hidden x-boss; the Echuilles
  bench and `--selftest-pose` on saves 7, 9 and 22 finish (PASS, or fail at once with a clear message).
- The five `tools/release.sh` checks still PASS, and `tools/xleft.sh sweep 7 15 27` stays exact.

## When done

Write `.scratch/selftest-fails/REPORT.md` in the worktree, first line `ready <sha>`: each failure's cause and fix,
the census table (test, box, before, after, time), and what is left. Commit it with `git add -f` as the last
commit, clean your run folders on both boxes, and stop.
