# Review and fix B363 editmode-corruption (Opus, medium)

You own the independent review of lane B363 in `/data/projects/ffx-unity-wt/editmode-corruption` (branch
`lane/editmode-corruption`). The implementer reported `ready b9b49470e`; its report is
`.scratch/editmode-corruption/REPORT.md`; the brief is `docs/lanes/briefs/B363-editmode-corruption.md`. The diff is
`git diff ffxu-dev...HEAD` (5 files, about 315 lines, tests only): `ResumeControlTests` no longer re-runs
`GameInput`'s static constructor, a new `StaticTablesGuard` (+ census test) and a hook in `RealDataIsolation`.

This blocks progress build 185: the full EditMode run crashed or hung 3 of 4 times since build 184.

## Do

1. The cause: is the claimed writer (`TypeInitializer.Invoke` on `GameInput` mid-run, stale JIT'd array addresses,
   GC reuse) consistent with every symptom in the brief (one-hour hang + audio-thread segfault, `table[-1]` in two
   consecutive UiWarmGlyphs tests, SIGABRT)? Read `proof1.log`/`proof2.log`. Any other `TypeInitializer`,
   `RunClassConstructor`, reflection writes to `static readonly` fields (`FieldInfo.SetValue`), or `Unsafe` writes in
   FFXU tests or runtime that the census misses (e.g. via `typeof(X).GetField(...).SetValue`)? A miss is a blocker
   only if it can cause the same class of fault; then extend the census.
2. The B42 test still proves what B42 needed (the input turn starts as the identity), now without re-running the
   constructor. Reading IL: is it robust (Mono vs IL2CPP not relevant to EditMode, but compiler changes to the
   initialiser's order)?
3. `StaticTablesGuard`: runs after every test — cost per test (it must stay cheap: the suite is ~4,169 tests),
   no allocations that trip the 0 B allocation tests (MessageViewBare and friends), and it names the guilty test.
4. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "StaticTablesGuard|ResumeControl|PcMenu|GameInput|MessageView"`.
- One full `tools/unity.sh test EditMode` run (background, wait on its PID); it must pass with 0 failed.
- No native change: skip native checks unless you change native code.

## Finish

Write `.scratch/editmode-corruption/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`),
line 2 `reviewed head <sha>`, then findings, fixes with commits, checks and follow-ups. Commit it last
(`git add -f` for REVIEW.md only, then commit it), then stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Long jobs run in the background; wait on their exact PID and keep working.
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded. No subagents. No players.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
