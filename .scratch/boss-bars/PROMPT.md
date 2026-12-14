# B320 boss-bars (agy, Gemini 4 Neon)

You are the implementer of lane B320 `boss-bars` in the FFX Unity port (FFXU). Your worktree is
`/data/projects/ffx-unity-wt/boss-bars` (branch `lane/boss-bars`). Work only there.

1. Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules).
2. Read the brief `docs/lanes/briefs/B320-boss-bars.md` and do everything it says, in order: PLAN.md first, then the
   API 14 graphics elements, then the mod, then polish with your own clips and pictures, then the report.
3. Keep `.scratch/boss-bars/STATE.md` current (what's done, what's next) so you can resume after a crash.
4. You may and should look at images: the original's screenshots in `/data/projects/ffx-bossbars/site/img/` and
   your own pictures and clips. Judge the look yourself and iterate until it's polished.
5. Long jobs (builds, player runs) go in the background; wait on their exact PID and keep working. Never end your
   turn while waiting. Commit each working step.
6. Finish with `.scratch/boss-bars/REPORT.md` (line 1 `ready <sha>` or `blocked <sha>`), committed last with
   `git add -f`, then stop.
