# B565 selftest-gameover-all: every battle self-test fails fast when it loses its battle

BACKLOG B544 follow-up (a): B544 added `SelfTestGameOver.Watch` (a battle self-test that loses FAILs at once, naming
the battle) to Smarter Autobattle's self-test only. About 26 other battle self-tests still wait out their whole run
limit (up to 300 s) when the party dies, which wastes release and lane time and hides the cause.

## Read first

- BACKLOG "B544 autobattle-editor-followups"; `Runtime/SelfTests/SelfTestGameOver.cs` and its use in
  `Runtime/Modding/SmartAutobattleSelfTest.cs`; the other self-tests that start or wait on battles (grep for
  `--battle=`, `BattleStart`, `selftest` classes that enter battle).

## Do

1. Wire `SelfTestGameOver.Watch` into every self-test that runs a battle, through one shared place (the self-test
   battle helper or step runner), not 26 hand edits, so new battle self-tests get it for free.
2. A census test: every self-test class that enters battle is covered (fails if one is not).
3. Prove it live: one wired self-test with a planted party wipe (developer save, a test-only flag) FAILs within
   seconds with the battle named; a normal run still PASSes.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "SelfTest|<classes you touch>"` with
  `tools/check-test-filter.py`. Live hidden on x-boss: `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/selftest-gameover-all`.

## When done

`.scratch/selftest-gameover-all/REPORT.md`, first line `ready <sha>` or `blocked <sha>`.
