# Lane B130 `log-exceptions`: no exception repeats in the player log, and the checks fail when one does

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree). Note "Fix the class, not the
  instance" and "Frame time is work, not the gap".
- `docs/lanes/BACKLOG.md`, the entry "B124 `ssao-normals` landed 5dccfb80" and its follow-ups (1) to (3).
- `.scratch/landed/ssao-normals/REVIEW.md` (main tree, `/data/projects/ffx-unity`; read only), "Follow-ups".
- The code: `Runtime/UI/Battle/BattlePortraits.cs` (`DrawCell`, the draw lists built around line 1140 and kept for
  2 s), `Runtime/Look/AmbientOcclusion/SsaoSelfTest.cs` and `AmbientOcclusionSettings.cs`, and how `tools/release.sh`
  and `tools/xleft.sh` keep each run's `player.log`.

Write in English. One commit per step (or more).

## The problem

1. **Battles throw the same exception hundreds of times.** `BattlePortraits.DrawCell` throws
   `ArgumentNullException` (material null) from `cmd.DrawRenderer`: 120 and 308 times in two battle runs of B124's
   review. It is older than B124. A likely cause: a portrait's draw list keeps its materials for up to 2 s, and a
   material destroyed in that time (a look switch, a fader's or outline's material instance, a model swap) is a
   destroyed Unity object, so the `material == null` check made when the list was built no longer holds. Confirm the
   real cause from the log's stack and the code before you fix it.
2. **Nothing catches this kind of fault.** Every check passed while the log filled with the same exception. Any
   other system can do the same thing without anyone seeing it.
3. **B124 leftovers.** `SsaoSelfTest` sets URP's private `m_Settings` by reflection, which IL2CPP may strip, and the
   tune grid then skips without saying so. `--ao=low` and `--ao=high` are accepted and both mean On.

## What to do

1. **Find the class.** Run the release checks, the sweep (`tools/xleft.sh sweep 7 15 27`), a few battles (save 7
   `--battle=...`, a boss, a multipart fight), a look switch (F7) in battle and in the field, and the Esc menu. Count
   every exception and error in each `player.log` by message and top stack frame. Make a census table: message, where,
   how many per minute, and since when if you can tell.
2. **Fix each at its cause.** Each fix follows a rule that covers the whole kind of fault, not only the line that
   threw. For cached Unity objects: check them when they are used, not only when they are cached, or drop the cache
   when its owner changes. Never swallow an exception with an empty catch. Where the right result is "skip this
   draw", skip it and count it.
3. **Make the checks see it.** Add a log scan to the release checks and to `tools/xleft.sh`'s result: a run fails, or
   at least warns, when any exception repeats more than N times. Choose N, list the exceptions that are allowed, and
   give the reason for each. Say which you picked (fail or warn) and why. It must stay fast.
4. **B124 leftovers:** make `SsaoSelfTest` report "tune grid skipped: no m_Settings" when the field is missing, or
   keep it with `[Preserve]` or `link.xml`, so it works under IL2CPP. For `--ao=low|high`, either drop them or make
   them mean something real (sample count or downsample), and update the docs.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode 'BattlePortrait|Ssao|AmbientOcclusion|<yours>'` (use the
  real fixture names you find), and tests for each rule you add.
- The census again after the fixes: the same runs show 0 repeated exceptions, or only the allowed ones.
- Portrait cost before and after on x-left `--exclusive` in one battle: main-thread work, render thread and GPU
  (mean, p95/p99). Portraits look the same (pictures before and after).
- `tools/xleft.sh sweep 7 15 27` stays exact.

## When done

Write `.scratch/log-exceptions/REPORT.md` in the worktree, first line `ready <sha>`. Include the census table before
and after, each fix and what it covers, the log scan and its threshold, and the test totals. Commit it with
`git add -f` as the last commit, clean your run folders on both boxes, and stop.
