# Lane B105 `build-speed`: lanes stop waiting for Unity and player builds

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree), especially "Test only what you
  touched" and "Never sit waiting";
- the build tools: `tools/shared.sh` (the build and Unity slots, `FFXU_BUILD_SLOTS` 2, the release priority queue,
  the proven-result stamps), `tools/unity.sh` (one editor run per command: mirror sync, `check` = `CompileAll`,
  `test [mode [filter]]`, `build linux64`, `quickbuild` = dotnet over the generated csproj files), `tools/capped.sh`
  and `tools/ffxu.slice` (the 8-core / 18 GB cap), `tools/xleft.sh` (player runs and the copy to the boxes),
  `tools/release.sh`, `tools/wt.sh` (a new worktree's mirror and Library start empty), `docs/dev-tools.md`;
- the lanes' notes on their waits: `/data/projects/ffx-unity/.scratch/build-waits/*.md` (lanes write these while
  they wait; read them as they arrive), and the editor logs `.scratch/unity-*.log.*` in each worktree
  (`/data/projects/ffx-unity-wt/*/.scratch/`).

Write in English. One commit per step (or more).

## The request (owner, 2026-12-06)

> "an agy agent said: 'Still waiting for a Unity build slot on task-663 (BattleUiTests + Linux64 build + x-boss
> sync); I'll wait for it to finish.' we should really try to avoid them ever waiting for this kind of thing. If an
> agent is ever waiting, they can spend time on optimizing the build process etc so that there will be less waiting
> in future."

Today about 20 lanes share 2 heavy-job slots on this machine (memory is the limit: 61 GB, ~8 GB free with two batch
editors and the owner's interactive editor). Every `check`, every filtered test and every player build starts a
fresh batch editor (start-up, domain reload, asset refresh) and holds a slot the whole time, so a one-line lane can
queue for half an hour.

## What to do

1. **Measure first.** Log every slot wait and hold (who: worktree and command; queued, got the slot, released) to
   `/data/projects/ffx-unity/.scratch/build-lock.log`, and print the current holders (worktree, command, how long)
   in the "Waiting for..." message. From a day of logs and the editor logs: the time split per job kind (lock wait,
   sync, editor start, import, compile, tests, player build, box sync) and the memory each editor takes. Put the
   table in REPORT.md before you change anything big.
2. **A compile check without a slot.** `tools/unity.sh check` compiles with `dotnet build` over the generated
   csproj files (the `quickbuild` path) when they are current, with no editor and no Unity slot (a light lock of
   its own); it falls back to the editor when the project files are stale (new files, asmdef or package changes) and
   says so. It must report the same errors as `CompileAll` (show a broken file caught by both).
3. **Warm editors for small jobs.** Look at keeping one batch editor alive per worktree (or one shared) that takes
   compile and filtered-test requests from a command folder, so a lane's small check skips the editor start and the
   asset refresh; measure it. Only if it saves real time and memory allows; otherwise say why not.
4. **Cheaper player builds.** A Linux player built for a test: reuse the last player when only C# changed (a
   scripts-only build, `BuildOptions.BuildScriptsOnly` or the equivalent for the backend) and copy only what changed
   to x-boss/x-left (rsync deltas, the native plug-in only when its hash changed). Measure before and after.
5. **New worktrees start warm.** A new worktree's mirror Library is seeded from the main tree's (copy-on-write or a
   local cache server/Accelerator if it's free and allowed), so a lane's first check is not a full import.
6. **Slots by size.** If the log shows small jobs (filtered tests, checks) stuck behind long ones (full suite, player
   builds), give small jobs their own slot or a queue that lets them go first, within the memory cap (say how much
   memory each kind takes, from step 1).
7. Update `docs/dev-tools.md` and RULES's lines on the tools, and tell the lead what every lane should change in how
   it runs jobs.

## Checks

- Tests for the new tool behaviour (the repo's shell tests under `tools/tests/`, or a script that runs each path):
  the quick check catches an error the editor catches, a stale project falls back, the lock log is written, a
  scripts-only player runs (smoke on x-boss hidden).
- Before/after numbers: a `check` with no wait, a filtered test, a player build plus sync, a new worktree's first
  check; and the median and worst lock wait over a few hours of real lanes before and after.
- `tools/unity.sh check` and the EditMode classes you touch (RULES: test only what you touched). Don't run the full
  suite unless you change C# shared code.
- Land in small steps: each step is useful alone, and the lead lands the lock log and the quick check first. Say
  "ready <sha> (step N)" in `.scratch/build-speed/STEP.md` after each step that can land, then keep going.

## When done

Write `.scratch/build-speed/REPORT.md` in the worktree, first line `ready <sha>`: the measurements, each change and
its saving, what lanes should do differently, the test results. Commit it with `git add -f` as the last commit, and
stop. A review follows (RULES).
