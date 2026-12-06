# Lane B128 `selftest-stall`: every self-test fails fast when it stops moving, and one list of self-ending flags

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree). Note the rule that a check fails at
  once when its position or step hasn't changed for about 5 s, and "Fix the class, not the instance".
- `docs/lanes/BACKLOG.md`, the entries "The other self-checks that press still wait for their timeout" and "One list
  of self-ending flags".
- The code: `unity/FFXUnity/Assets/FFXU/Runtime/SelfTests/` (48 self-tests), `Runtime/UI/UiSelfTest*.cs`
  (`--selftest-ux` already fails 5 s after its step stops advancing: `UxStalled`), `AlBhedTest.cs` and
  `ButtonPromptTest.cs` (their own `StallSeconds`), `Runtime/Boot.cs` (`SelfEndingFlags`, `IsSelfEnding`),
  `Runtime/Debug/FpsHud.cs` (`AutomationPrefixes`), `Runtime/GameHost.cs` (`IsToolRun`) and
  `Runtime/Setup/SetupDiscovery.cs`.

Write in English. One commit per step (or more).

## The problem

1. **Most self-tests run to their whole timeout when they get stuck** (90-420 s, `--selftest-timeout`), so a stuck
   check costs minutes of a lane's or a release's time and says only "timeout in phase N". Only a few (`--selftest-ux`,
   Al Bhed, button prompts) fail as soon as they stop moving, each with its own code.
2. **The flags that make a run end itself are listed three times** (`Boot.SelfEndingFlags`,
   `FpsHud.AutomationPrefixes`, `GameHost.IsToolRun`), with small differences (`--selftest-firstrun`), so a new flag
   added to one is missed by the others.

## What to do

1. **One stall rule for every self-test.** A small shared helper (for example `SelfTestProgress`): a test reports
   progress (its step or phase, plus whatever moves: a position, a frame count, a counter it waits on), and the
   helper fails the test when nothing has changed for a stall limit (default 5 s of real time, `--selftest-stall=S`
   to change it), with a message naming the step and what it was waiting for. Steps that legitimately wait longer
   (a room load, a movie, a long battle animation, an import) say so with a longer limit for that step, not by
   turning the rule off. The overall `--selftest-timeout` stays as the last resort.
2. **Use it in all 48 self-tests and in `UiSelfTest`** (`--selftest-menu`, `--selftest-battle`, `--selftest-title`,
   `--selftest-speed`), and move `UxStalled`, Al Bhed's and button prompts' own stall code onto it. List every test
   and its stall setup in your report (a census table: test, steps, per-step limits, before/after).
3. **One list of self-ending flags**: `FpsHud` and `GameHost` (and `SetupDiscovery`) call `Boot`, with the
   `--selftest-firstrun` exception kept where it is needed, and a test that pins the list's behaviour.
4. **Prove it catches a stall**: a planted stall (a hidden `--selftest-plant-stall` flag, or an EditMode test of the
   helper with a fake clock) fails within the limit, with the right message.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode '<your filter>'` with tests for the helper (moving, stalled,
  a long-wait step, the timeout still last) and the flag list. Shared code (`Boot`): run the full EditMode suite once.
- Live on x-boss hidden (`tools/xleft.sh --host x-boss run --headless ...`): five self-tests from different areas
  still PASS in about the same time as before (say `--selftest-ux`, `--selftest-menu`, `--selftest-battle`,
  `--selftest-water`, `--selftest-shop`), and the planted stall fails within its limit.
- The four `tools/release.sh` checks still pass (run them as release.sh does, or say which you couldn't run).
- `tools/xleft.sh sweep 7 15 27` stays exact.

## When done

Write `.scratch/selftest-stall/REPORT.md` in the worktree, first line `ready <sha>`: the helper, the census table,
the planted-stall result, the timings before and after, and the test totals. Commit it with `git add -f` as the last
commit, clean your run folders on both boxes, and stop.
