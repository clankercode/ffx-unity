ready 5bf5b2477

# B500 release-checks-2 REPORT

## What changed

1. **New late-save check in `tools/release.sh` (brief item 1).** `"save-editor|x-left|--selftest-save-editor-attributes
   --devsave=108 --mods --language=en --assume-focus"` appended to the checks array, sixth to launch.
   - Host **x-left**, chosen from measured slot use: checks launch 4 s apart, so save-editor starts at t≈20 s; on
     x-left the smoke check's slot frees at ~16 s (release-228: smoke 16 s), while on x-boss the walk's slot frees at
     ~32 s (walk 20 s from t=12). Measured **22 s** on x-boss headless `--fresh` (live run below), so x-left starts
     ~12 s sooner and keeps x-left's set under ~42 s (overdrive ~32 s + save-editor from t≈20).
   - **Deviation from the brief's literal args, verified live**: the brief's
     `--selftest-save-editor-attributes --devsave=108 --assume-focus` FAILS (`ffx selftest save-editor-attributes:
     FAIL (mods not running: save-editor='')`, rc=1 in 19 s) because an automated run loads mods only when asked
     (`UserSettings.ModsForRun`, `--mods` required; B490's own live PASS also used `--mods`). The check carries
     `--mods --language=en` (the language pin other checks use too).
2. **End table agrees with the verdict (brief item 2).** One place decides a check's final state:
   `$keep/NAME.state` (`STATE|short reason`), written by `set_check_state` — by `menu_open_verdict` for WARN/FAIL,
   otherwise by `run_check` from the exit code. The summary's verdict line (`check_summary_verdict`) and the end table
   (`check_table_result` / `print_check_table`, which also fills `times`) both read it, so a WARN'd check can never
   show FAIL in the table and vice versa.
3. **Named verdict lines accepted (class fix found while doing item 1).** `SaveEditorAttributesSelfTest` logs
   `ffx selftest save-editor-attributes: PASS|FAIL (...)`, not the standard `ffx selftest: PASS|FAIL` the old parser
   required — the new check would have failed every release on a passing run. `check_has_verdict` (grep ERE
   `^ffx selftest(: | [A-Za-z0-9_-]+: )(PASS|FAIL)`), `check_result_lines` and `check_table_result` now accept the
   named form; detail lines (`... : waiting: ...`) still never count as a verdict.
4. **Tests (brief item 3), red-first.** New `tools/tests/test_release_checks_table.sh` (committed failing first,
   5a70d4215, before any release.sh change) and `tools/tests/test_release_menu_open.sh` sourcing extended. The
   stand-in `xleft.sh` emits the real named verdict format for save-editor.
5. **Docs (brief item 4).** `docs/dev-tools.md` "Progress builds" section: the save-editor check with host, measured
   seconds and slot reason; the WARN/final-state table rule; both test commands.

## Checks run (all with `|| { echo STEP FAIL; exit 1; }` per step)

- `bash tools/tests/test_release_menu_open.sh` → `release menu-open test: PASS (7 cases)` (before and after the
  ffxu-dev merge).
- `bash tools/tests/test_release_checks_table.sh` → `release checks table test: PASS (5 cases)`: save-editor once in
  the checks list with the brief's args; WARN (confirmed flake and busy report-only) in state, summary and table, never
  FAIL; real failure stays FAIL with the log's FAIL line; confirm-fail FAIL; save-editor crash and named FAIL are
  FAILs in the table; named PASS passes (rc 0) and its line is in the table over the whole real checks list.
- `bash -n tools/release.sh` OK.
- `shellcheck`: not installed on this machine ("no shellcheck"). Verified by command, not assumed.
- **Live run of only the new check** (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/release-checks-2 tools/xleft.sh --host
  x-boss run --headless --fresh --timeout 120 -- ...`, player built by this lane and synced): first attempt with the
  brief's literal args FAILED in 19 s (mods not running — see above); with `--mods --language=en` added:
  rc=0, **22 s**, `ffx selftest save-editor-attributes: PASS (Strength +1/-1, HP -1/+1, max HP +100, an aeon's page,
  an ability taught, forgotten and taught again, the Overdrive modes, save+reload, an edit on the reloaded record
  kept)`; log-scan: 0 exception/error lines. Evidence: `.scratch/release-checks-2/live-save-editor.passline`
  (the raw `.out` names a home path and fails check-privacy, so only the verdict lines are committed).
- `python3 -I tools/check-privacy.py` before every commit: clean.
- Never ran `tools/release.sh` itself; no `--publish`; no Unity/EditMode run (shell-only lane, per brief).

## Commits (on `lane/release-checks-2`)

- 5a70d4215 tests (red-first)
- 9974fda38 release.sh + tests
- 5b61123c5 docs
- 5bf5b2477 merge `ffxu-dev` (clean; tests re-run PASS after the merge)

## Cleanup

Both boxes' run folders removed (`clean --all` on x-left and x-boss; x-boss freed 319M). Local lane run logs under
`.scratch/xleft/20261217-*` deleted (verdict lines kept in the evidence files). `.build/player` left for the lead's
reuse. No background processes of ours remain (the build waiter exited on completion).

## Follow-ups / notes

- B500's brief should be corrected: the check needs `--mods --language=en` (or the class should note that automated
  runs opt into mods per run).
- The one live measurement was on x-boss (the brief prescribed that host); x-left's 22 s is an estimate from slot
  math, not measured on x-left itself.
- If another named self-test joins the checks later, `check_has_verdict`'s regex already covers it; no per-check work.
