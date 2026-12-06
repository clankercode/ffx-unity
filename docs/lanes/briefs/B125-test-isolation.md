# Lane B125 `test-isolation`: EditMode tests never read or write the machine's real settings

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree). Note "Fix the class, not the
  instance".
- `docs/lanes/BACKLOG.md`, the Dev tools entry "EditMode tests that read the live look or the saved settings must
  pin them".
- The fix for the one test that failed: commit 17eeeca8 (`ShadowRuleTests`, `LiveLook.ResetForTest` /
  `LiveLook.ForgetForTest`), and `LiveLookTests` for the `[SetUp]`/`[TearDown]` pattern.
- Where the statics come from: `Runtime/UserSettings.cs` (`Current => _current ??= Load(Paths.Data)`, `Save`),
  `Runtime/Look/LiveLook/LiveLook.cs` (`Classic`, loaded once from the saved settings), `Paths.Data`, and the other
  statics loaded from real files (`GameInput` bindings, `AlwaysAtOne.On`, `GameSettings`, keys in `FfxuKeys`).

Write in English. One commit per step (or more).

## The problem

An EditMode test that reaches `LiveLook.Classic`, `UserSettings.Current` or any other static loaded from the
editor's real data folder (`~/.config/unity3d/ffx-unity/FFX Unity/settings.json` on this machine) gives a result that
depends on the machine. `ShadowRuleTests` passed in a lane worktree (Remastered saved there) and failed on the main
tree (`"ClassicLook": true` saved here). Worse, during a filtered EditMode run at 02:57 the real `settings.json`
changed: some test writes the developer's own settings.

## What to do

1. **Find every test that reads a real-file static without pinning it.** Run each EditMode fixture with the saved
   settings flipped (Classic and Remastered, a non-default UI scale, rebinds) in a temp data folder, and list the
   tests whose result changes. Static reading helps, but the run is the proof.
2. **Find what writes the real settings.** Make any write to the real data folder during a test fail loudly (a guard
   in the save path that trips under the test runner unless the data folder is a temp one). Fix each writer.
3. **Fix the class.** One test-wide rule, not 15 hand-pinned fixtures: an assembly-level setup (NUnit
   `[SetUpFixture]` or a base class) that points `Paths.Data` at a fresh temp folder, resets `UserSettings`,
   `LiveLook` and the other cached statics to their defaults before each fixture, and clears them after. Tests that
   need a look or setting pin it explicitly. Keep each runtime change small and internal (test hooks under
   `InternalsVisibleTo`), and leave player behaviour unchanged.
4. **Keep it from coming back.** An EditMode test that fails if any test leaves the real data folder's files changed
   (hash before and after the run), and a line in RULES under testing.

## Checks

- The full EditMode suite twice (it is shared code): once with the real settings set to Classic, once with
  Remastered, and both totals match, with `settings.json` byte-for-byte unchanged after each run (sha before/after).
- `tools/unity.sh check`.
- No player runs are needed; if you change runtime code that a player uses, one `tools/xleft.sh --host x-boss run
  --headless --selftest-devsave --devsave=7` smoke.

## When done

Write `.scratch/test-isolation/REPORT.md` in the worktree, first line `ready <sha>`: the tests that depended on the
machine (before/after), what wrote the real settings and the fix, the rule, the guard, and both full-suite totals.
Commit it with `git add -f` as the last commit, and stop.
