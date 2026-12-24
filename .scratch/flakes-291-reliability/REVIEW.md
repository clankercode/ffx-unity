land

# Review 1: flakes-291-reliability

HEAD `4474795af`, base `0ac05e973`. 0 blockers, 0 majors, 5 minors. No minor needs a fix before landing.

## Findings

| # | Severity | Where | What |
|---|---|---|---|
| 1 | minor | `SaveEditorAttributesSelfTest.cs:148-152` | The first scan still throws on a JSON null row: `a["learned"]` on a null `JValue` is an `InvalidOperationException`. `Ability()` guards this; the scan does not. It cannot hang: `SelfTestSteps` turns the throw into a FAIL line at once. The native reader (`abilities_json`, `stats.rs`) only builds whole rows, so it is not reachable today. BACKLOG (b) "closed what was left" is slightly too strong. Fix: skip rows that are not a `JObject`. |
| 2 | minor | `RealDataIsolation.cs:139` | No test now notices a bundled mod whose load gets slower. smart-autobattle's median load is 55-88 ms in the lane's probes on a loaded machine (least 39 ms), against the game's 100 ms. The old 500 ms caught only a rise of about 6-10x, so little is lost, but I found no step-count check on a load. Follow-up: assert `BudgetSteps` after smart-autobattle's load. |
| 3 | minor | `ModNetApi56Tests.cs:249` | `ALoopOnTheLinkIsStoppedByTheBudget` took 0.52 s in three full runs before the lane; now 5.2, 8.8 and 7.9 s (mine), at a machine load of about 200. Acceptable to land: the cap bounds it. A tighter form is easy: a load and event budget of 0 around the `Fire`, as `TheClockAloneStopsAnEndlessLoop` does. That would also test the clock again; today this test ends at the cap. |
| 4 | minor | `BlitzScorersTests.cs:535` | The new window is stricter for `scorers_version`, but it drops an accidental guard. The old window also ran `name-mod`, which calls `scorers()`, with 256 B per update to spare, so a lost `scorers()` table cache would have failed it (from reading, not run). No other test checks that cache. Follow-up: one `rawequal` assert. |
| 5 | minor | `docs/lanes/RULES.md:345` | One line is 164 characters; the text around it wraps at about 120. The new rule says a fixture that loads bundled mods ends `CreateHost` in `BundledRunning()`. Three do; `BossBarsApi14Tests:100` and `CaptureFloatTests:92` have a `CreateHost` that does not. |

## What was asked

**(g) and B592**
- The game's budget is untouched: `ModHost.LoadBudgetMs = 100` (`ModHost.cs:129`), with no other writer in Runtime or Editor. `ModHost.cs` and `ModBudget.cs` are not in the diff. The only Runtime change here is a comment in `ModHost.Eval.cs`.
- Both stops are tested. Clock: `TheClockAloneStopsAnEndlessLoop`, `TheClockAloneStopsALoadThatNeverEnds` and `pattern`, each with `TrippedByLimit` false and steps within 256 of `FreeSteps`. Cap: `AssertStoppedByBudgetOrCap` requires exactly 50,000,000 on a cap stop.
- Runaway tests still end quickly, except finding 3. In my run `ALoadingLoopIsStoppedToo` took 1.4 s and `NativeCapsStopPatternDos` 2.8 s.
- `CreateHost` gives the mod's own error. `ABundledModThatDidNotLoadIsNamedWithItsError` passes, and the lane's probe shows `smart-autobattle: took too long and was stopped ... (loading: over its 0 ms budget)`.
- B592 (1)-(3) are accurate. `recurse` still has no step assert; the follow-up only asked for `pattern`.

**(b)**
- Null page, null row, missing list and missing `learned` all read as "not yet" in `Ability()`. `ReadingAbility` stops at 3 s, and every verdict on the row then calls `Finish(false, ...)`.
- The 3 s is the last read only. With the waits before it, a stuck "forget" step fails after about 17 s. The whole run is bounded at 240 s, under the 300 s limit.

**(f)**
- Not weakened for its subject: the bound went from 245,760 B to 0 B. The lane's probe reads 3,840 B for a number made on each poll (now red; the old bound passed it).
- The lambda reads the counter first and asserts nothing inside, as `AllocationWindowsRuleTests` requires; that test passed in my run.
- Under four allocating threads the lane's logs show 0 of 120 red after and 19 of 20 before.

**BACKLOG.md**
- No conflict with `ffxu-dev` `f47c7f904`. It is the only file both sides changed. The merged file keeps the `menu-instant-select` section and adds the lane's 16 lines.

**Scope**
- No edits to `native/`, `upstream/`, settings assets, `ProjectSettings`, `Packages`, multiplayer, UI API 66 or menu-instant-select. No machine paths.

**Report figures**
- I checked these against the logs and result files, and they match: 7 of 280 loads over 500 ms, the load ranges, 62/62 in five sessions, 0 of 120, 7-20 of 20 for BossBars, 969/966/0/3 and 531/530/0/1.

## Checks I ran

| Check | Result |
|---|---|
| `git status --short`, before and after | empty |
| `python3 -I tools/check-privacy.py` | `privacy: clean`, exit 0 |
| `tools/unity.sh check` | `FFXU compile ok`, exit 0 |
| `check-test-filter.py` with `filter.txt` | ok, selects all 7, exit 0 |
| `tools/unity.sh test EditMode` with `filter.txt` | 969 total, 966 passed, 0 failed, 3 skipped, 234 s, exit 0 (`.scratch/unity-EditMode.ii3C2x2Y.xml`) |
| `git merge-tree --write-tree ffxu-dev HEAD` | `1de86e7ac`, no conflicts, exit 0 |
| `git diff --check` | clean |

The 3 skips: one needs the game folder, two need the test relay.

## Not verified

- The planted-allocation, four-thread and red-before runs. They need a probe file under `Assets`, which this review may not write. I read the probe's source and its logs; the code has not changed since those runs. In my own run the general tests of the window passed (`LeastBytesCountsTheBodysOwnAllocation`, `LeastBytesStaysZeroWhileOtherThreadsAllocate`).
- The x-left self-test. I read the lane's log (PASS, one run) and did not run it again.
- The 23 other host fixtures (`filter-hosts.txt`). I read the result file only.
- The merged tree was not compiled or tested. `ffxu-dev` also changed `ModNetApi56Tests`, so the post-land run should include it.
- The whole EditMode suite: not run by the lane or by me.
- Test times on a quiet machine. Every time above was taken under heavy load from other projects.
- The cause of release 291's `EndReason` failure stays likely, not proven, as the report says.
