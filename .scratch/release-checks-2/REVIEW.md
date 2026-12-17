land with follow-ups

Review of lane B500 (`lane/release-checks-2`; the lane was ready at 5bf5b2477, report 8b9a99b95). glm-5.4, medium,
2026-12-17. `ffxu-dev` is merged three times, each clean: at the start, after B496 landed (25ec1393a), and a last
time as it moved again (558f94c8a, one brief file). No file of this lane's met a change on `ffxu-dev`.
Nothing here ran `tools/release.sh`, a player or `--publish` (the brief: none needed). The evidence is the reading of
every changed line of `tools/release.sh`, the two tests, and a scratch harness (not committed) that drives the real
`run_check` with a stand-in `tools/xleft.sh`: 13 cases, re-run on the merged tree.

Line numbers below are in `tools/release.sh` at HEAD unless they say "lane", which is 8b9a99b95.

## Fixed here (test first, red on the lane's code; one fix per commit)

### 1. A word that only begins with PASS or FAIL was taken as a verdict

- Lane `:369`, `check_has_verdict`: the pattern ended in `$2`, with nothing after it. The same prefix was in
  `check_result_lines` (lane `:363`), `check_table_result` (lane `:402`, `:406`) and the menu-open confirm
  (lane `:464`).
- On the lane's code, through `run_check` (harness):
  - `ffx selftest save-editor-attributes: PASSING 3 of 9 steps`, exit 0, no PASS line: rc 0, state `PASS|`. A pass with
    no verdict.
  - `...: FAILED at step 3 (trying again)` and then the PASS line, exit 0: rc 1, state `FAIL|`. A pass failed.
  - a passing run that also logs a `FAILED ...` detail line: the table row is that line, not the PASS line.
- It is latent today: the self-test's detail lines begin with `waiting:`, `started:`, `Tidus`, `after`, `ability`, ...
  (`SaveEditorAttributesSelfTest.cs:561`), none with PASS or FAIL. No release has been misjudged. One added
  `Log("PASSING 3 of 9")` would have passed a failed check, so the rule was wrong, not a case.
- Fix `3a393b352`: the verdict word stands alone, `([^A-Za-z0-9_]|$)`, which is the player's own rule
  (`MovieView.IsFailVerdict`, lane B229). Now at `:373`, `:365`, `:406`, `:410`; the confirm (`:469`) calls
  `check_has_verdict` instead of its own two greps, so there is one rule.
- Tests: `50993be73` (case 5 and the direct `check_has_verdict` checks; red first with "FAIL case 5 (passing): rc 0,
  want a failure") and `4b50e51ba` (the table's result line is a verdict line too; red on the lane's code).
- No regression on real logs: release-229's five player logs give PASS yes / FAIL no for all five with the new pattern,
  as with the old. `ffx selftest: PASSED (x)` and `ffx selftest: FAILED (x)` are not verdicts.

### 2. Comments and docs that said the wrong thing

- Lane `:134-135`: "x-left takes four hidden runs, x-boss two: four there, two here, all at once". x-left takes three
  (`tools/xleft.sh:56`; the brief says three; ffxu-dev's comment said three). The fourth launch waits in tmc. Now
  `:134-135`.
- Lane `:145-148`, the save-editor comment: the times were mixed up. "x-left's smoke slot frees at ~16 s" is 16 s after
  the smoke check's own start (t=4), so at t=20 in release-228 (the lane's reading; that folder is gone) and t=23 in
  release-229 (`smoke.secs` 19). "overdrive ~32 s → ~42 s" isn't the end of the set: overdrive already ends at t=42
  (release-229: 34 s from t=8), and the set ends with menu-open on x-boss at t=49 (33 s from t=16). Rewritten, with
  what was measured and what is an estimate: now `:145-150`.
- `docs/dev-tools.md`, the smoke-checks bullet: the lane's edit dropped "on x-boss" (the walk and the Esc menu's open
  read as x-left checks) and "(its three slots)". Restored (`:1586-1589`); the save-editor sentence rewritten
  (`:1607-1612`), including why the check needs `--mods`.
- Commit `0773e6b35` (comments and docs only).

## Checked against the brief's list: no change needed

**One final state per check.** `set_check_state` (`:379`) is the only writer; `run_check` reads it once at the end
(`:564-567`) and writes PASS or FAIL only when no verdict left one. `menu_open_verdict` sets a state on every path it
takes: WARN at `:442`, `:445`, `:478`, FAIL at `:451`, `:493`, `:496`. It leaves none only when it changes nothing,
and then rc decides. Through `run_check`:

| case                                             | rc   | state                 | table                         |
| ------------------------------------------------ | ---- | --------------------- | ----------------------------- |
| timeout after its PASS line (exit 124)          | 124  | `FAIL\|`              | FAIL, never its PASS line     |
| crash before any line (exit 139)                 | 139  | `FAIL\|`              | FAIL (no result line)         |
| exit 0 and no verdict line                       | 1    | `FAIL\|`              | FAIL (no result line)         |
| PASS then FAIL, exit 0                           | 1    | `FAIL\|`              | the FAIL line                 |
| FAIL then PASS, exit 0                           | 1    | `FAIL\|`              | the first FAIL line           |
| PASS and a repeated exception (log-scan)         | 1    | `FAIL\|`              | FAIL (no result line)         |
| busy box: tmc's exit 75, then a pass             | 0    | `PASS\|`              | the PASS line                 |
| stale state file in `$keep` (see below)           | this attempt's | this attempt's | this attempt's line          |
| menu-open WARN (confirmed flake; busy x-boss)    | 0    | `WARN\|same reason`   | WARN, the same reason         |

The stale row: `WARN|...`, `FAIL|...` or `PASS|` left in `$keep` by an earlier attempt at the same build number gives
this attempt's rc and state (all three were planted before a pass; `PASS|` also before a real FAIL), and the stale
reason is in neither the summary nor the table.
The state file is removed twice: in the launch loop before the check starts (`:590`) and in `run_check` (`:507`).
Tests: the lane's 2, 2b, 3, 3b-3d; `50993be73` adds 3e, 3f and 4b.

**Which line wins.** FAIL, whichever order the lines are in: any FAIL line in the log makes rc 1 (`:525`), and the table
then shows the first FAIL line. A PASS over a FAIL is never a pass, in the confirm too (`:469`).
A detail line is never a verdict: `ffx selftest x: waiting: ...` doesn't match, and after fix 1 neither does a line
that only begins with the word.

**`set -e`, pipefail, quoting.** Every `grep` that may find nothing is in a condition, or ends in `|| true`, or feeds a
pipe that ends in `|| true` (`:365-366`, `:373`, `:406`, `:410`). The `read`s that could meet a final line without a
newline use here-strings (`:389`, `:399`), which add one. Check args stay one word: they are read with
`IFS='|' read -r name host pargs`, passed quoted, and split on purpose at `:516` (`# shellcheck disable=SC2086`).
`menu_open_verdict` runs in a `&&` list (`:559`), where `set -e` is off inside it, as its comment says.
shellcheck is not installed, so this is by reading.

**x-left timing.** Launch offsets: cameras t=0, smoke t=4, overdrive t=8, walk t=12, menu-open t=16, save-editor t=20.
Release-229 seconds: cameras 33, smoke 19, overdrive 34; walk 21, menu-open 33. So save-editor launches when all three
x-left slots are taken, and takes the smoke check's at about t=23. Its run took 22 s on x-boss (`--fresh`, headless),
so it should end near t=45-47. The set ends today at t=49 (menu-open on x-boss). The check adds seconds at most, and
nothing to the per-check `--timeout 300`: its own time is about 22 s, and a slot wait is tmc's and is not counted
(`tm-ci-lease docs/lease-service-ops.md`). Had it been put on x-boss, it would start at t=33 and end at t=55.
The host is the right one. The 22 s on x-left is an estimate, as the report says.

**`--publish` and the README.** `--publish` reads `release-NNN-README.md`, `release-NNN-checked.md` and
`progress-CHANGES.md` (`:78`, `:104-107`). `CHECKED_BLOCK` is `release-NNN-checked.md`, which the lead writes. Nothing
outside `tools/release.sh` reads `.state` or `.summary` (a search of `tools/`), and the summary's verdict lines are
unchanged in form. `.state` is one more file per check in `$keep`, next to `.log`, `.out`, `.scan`, `.secs`,
`.summary`.

**`--mods --language=en`, which the brief didn't ask for.** The brief's literal args fail: the self-test stops with
`FAIL (mods not running: ...)` because an automated run loads mods only when asked (`UserSettings.ModsForRun`;
`SaveEditorAttributesSelfTest.cs:105`). `--mods` only switches mods on for the run: the self-test prepares its own mod
copies and isolates them (`ModRuntime.FolderOverride`, `BundledOverride`). `--language=en` pins the row labels the
check reads, as the overdrive and menu-open checks do. The deviation is right.

## Follow-ups (not fixed here)

1. **Watch the first release's `save-editor` row.** The check has only been run live on x-boss: by B490 and by this
   lane (22 s). On x-left it is an estimate. If it fails or is slow there, `FFXU_RELEASE_SKIP=save-editor` leaves it out
   of one build, or move it to x-boss (it would then start about 10 s later).
2. **The report's "if another named self-test joins the checks later, `check_has_verdict`'s regex already covers it; no
   per-check work" is true for one shape only**, `ffx selftest NAME: PASS|FAIL`. Seven other named self-tests log
   `ffx selftest NAME PASS: ...`, with a space: sky, room-warp, room-graph, debug-launcher, cloister-manual, atel-view,
   atel-breaks. `screen bench` has a space in its name. Such a check would pass its run and then FAIL with "failed
   without a "ffx selftest: FAIL" line (... missing PASS)", the safe way round. When one joins: widen `:373` and
   `:365`, and add a case. It failed nothing today, so I left it.
3. **`check_table_result` (`:406-407`) says `FAIL (no result line)` when the log has no FAIL line**, which is also
   what a timeout after a PASS line and a log-scan failure look like. The summary has the reason (`:549-552`). A short
   reason in the state (`set_check_state "$name" FAIL "run limit"`) would put it in the table too.
4. **`run_check` `:564`**: `IFS='|' read -r state _ < "$keep/$name.state"`. Under `set -e` in the check's process, a
   state file without a final newline would end the check there: no summary, no `.secs`. Unreachable through
   `set_check_state`, which always writes one. A `|| true` would close it.
5. Small: the summary text at `:552` says `"ffx selftest: FAIL" line`, and the named form is accepted too; a named
   check's detail lines (`ffx selftest save-editor-attributes: waiting: ...`) are not in its summary, so a timeout
   there leaves one line; the `ops-cameras(-quick)?: FAIL` alternative at `:365` is now covered by the named one.
6. For the lead at landing: BACKLOG "## B490" follow-up 3 and "## B493" follow-up 2 are what this lane did. BACKLOG is
   untouched by the lane or by this review. The brief's item 1 gives args that don't work without `--mods`; the lane's
   report says so too.
7. `tools/tests/test_release_checks_table.sh` now takes about 6 s (the busy-box case sleeps 5 s once).

## Checks (after the last merge, from the worktree root)

- `bash -n tools/release.sh`: OK.
- `bash tools/tests/test_release_checks_table.sh`: `release checks table test: PASS (5 cases)`.
- `bash tools/tests/test_release_menu_open.sh`: `release menu-open test: PASS (7 cases)`.
- `python3 -I tools/check-privacy.py`: clean before each commit.

## Commits on `lane/release-checks-2`, after the lane's 8b9a99b95

- 50993be73 tests: one state per check (timeout, stale state, busy box); red: a verdict word stands alone
- 4b50e51ba tests: the table's result line is a verdict line too (red on the lane's code)
- 3a393b352 fix: a verdict word stands alone (PASSING/FAILED lines are detail lines)
- 0773e6b35 docs: the checks' hosts and slots, save-editor's times, a verdict word stands alone
- 25ec1393a Merge branch 'ffxu-dev' into lane/release-checks-2
- 93114d5e3 review(release-checks-2): land with follow-ups (this file)
- 558f94c8a Merge branch 'ffxu-dev' into lane/release-checks-2

Not verified: anything on a box (no player run); shellcheck (not installed); the check's time on x-left.
