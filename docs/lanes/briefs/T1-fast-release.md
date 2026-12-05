# Lane T1 `fast-release`: a progress build in under 10 minutes, as a tracked tool

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, player runs
only through `tools/xleft.sh`, commit messages without attribution lines). Dev tooling.

## Why

The owner, 2026-12-05 21:01, about build 041: "this has been taking a long time, does it always take so long to do a
release? We must speed it up if so. It's going to waste our time and quota otherwise."

## What happens now (read it first)

The lead copies an untracked script per build (`.scratch/release-NNN.sh` from the previous one, then
`.scratch/publish-NNN.sh`). Builds 036-040 took 13 to 24 minutes from first step to last; 041 took longer. From
build 040's log (`.scratch/release-040.log`, main tree):

| Step | 040 | Notes |
| --- | --- | --- |
| native build (Linux) | 5.5 min | often nothing changed since the last build |
| clippy | 2.8 min | the lanes ran it before landing |
| native tests | 0.6 min | |
| Unity compile check | 1.1 min | |
| EditMode tests | 1.1 min | the lane's post-land check often ran it at the same commit |
| Linux player build | 1.4 min | |
| 4 smoke runs on x-left, one after another | 11 min | the camera self-check alone took 7 min |

Build 041 also waited about 6.5 minutes for the shared build lock (`.scratch/build.lock`, `tools/shared.sh`) behind
lanes' Unity jobs.

## What to do

One commit each; stop after any step if the next turns out large, and say so in the report.

1. **A tracked release tool:** `tools/release.sh NNN SLUG` (and `--publish`), replacing the per-build copies. It writes
   the same log, README fill-in, CHANGES.md and folder layout as `.scratch/publish-040.sh` does now (read both 040
   scripts, and `/data/progress/ffxu/040-smooth-fx-targets/`). The README text itself stays the lead's
   (`.scratch/release-NNN-README.md`); the tool fills COMMIT, CHECKED_BLOCK and CHECKS_OPEN.
2. **Skip what's already proven, safely:**
   - Native: build, clippy and tests only when `native/` changed since the last progress build's commit (or the
     installed plug-in doesn't match); otherwise say "native unchanged since <commit>" and reuse the installed one.
   - EditMode: reuse a passing result recorded for the exact HEAD commit (a small stamp file next to the
     `.scratch/unity-EditMode.*.xml` results, written by `tools/unity.sh test` when run at a clean HEAD in the main
     tree); otherwise run it.
   - Never skip the player build or the smoke runs.
3. **Smoke runs in parallel.** The four checks (Besaid start, cameras, walk after load, Swordplay in battle 6) run at
   once: three on x-left's shared slots and one hidden on x-boss, each with its own run folder, waited on by exact PID.
   Fail if any fails, and print each one's result line.
4. **A short camera check for releases.** `--selftest-ops-cameras` takes 7 minutes. Add a quick mode (for example
   `--selftest-ops-cameras=quick`) that checks each mode once (enter, move, leave) in under 90 s, for the release;
   the full one stays for lanes. Coordinate with the lead: lane B41 `third-person-view` owns the camera self-test's
   stages right now. Add the mode as a separate entry path and touch none of their stages.
5. **The build lock.** The release waits behind lanes' Unity jobs. Add a priority: a waiting release takes the lock
   before newly queued lane jobs (a "next" file the lock takers check), without interrupting a job that's running.
6. **Measure.** Run the tool once end to end on the main tree's HEAD into a scratch folder (not `/data/progress`),
   with and without unchanged native, and report each step's time. Target: under 10 minutes with native unchanged.

## Checks

- `bash -n` and shellcheck on the new scripts; a dry run (`--dry-run`) that prints the plan without building.
- The release's output folder matches 040's layout (README, CHANGES.md, ffx.sh, linux64/ without
  BurstDebugInformation or .scratch).
- Gates: `tools/unity.sh check`, `tools/unity.sh test` (0 failed) if C# changed; native tests if native changed.

## Files you own

- `tools/release.sh` (new), the stamp in `tools/unity.sh test`, the lock priority in `tools/shared.sh`, the quick
  entry in the camera self-test (no stage changes), `docs/dev-tools.md`'s release section, `docs/lanes/RULES.md`'s
  progress-build lines.
- Don't edit lanes' files; don't run anything in `/data/progress/ffxu/`.

Merge `ffxu-dev` before you start and again before you say ready. Unity re-saves settings assets during checks:
restore them before committing (RULES).

## When done

Message the lead "ready fast-release <sha>" with: the step times before and after, what is skipped and when, the
dry-run output, and anything left.
