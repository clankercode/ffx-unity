# B500 release-checks-2: a late-save check in the release, and the end table after a menu-open WARN

Two follow-ups in `tools/release.sh` (the hourly progress build's script), from two landed lanes:

- B490 devboot-sphere-totals follow-up 3 (BACKLOG "## B490"): "Add `--selftest-save-editor-attributes --devsave=108` to
  release.sh's checks (a late-save check)."
- B493 menu-open-confirm follow-up 2 (BACKLOG "## B493"): "After a menu-open WARN the end-of-release table still prints
  x-boss's FAIL line."

## What is known

- `tools/release.sh` ~133-150: the `checks=( "name|host|args" ... )` list; every check runs at once (x-left takes
  three hidden runs, x-boss two). `FFXU_RELEASE_BOX` moves them all to one box. Each check writes
  `$keep/<name>.summary`, and the script prints a table of results at the end (`summary`, ~538).
- `menu_open_verdict` (~374, lane B493) turns a timing-only failure into a WARN with rc 0, but the table at the end is
  built from what the check first printed, so it still shows FAIL.
- The tests: `tools/tests/test_release_menu_open.sh` (B493, 7+2 cases, stubs the player and xleft.sh); copy its way of
  stubbing for new cases.
- Save 108 is a developer save (late game, all eighteen characters' stats). `SaveEditorAttributesSelfTest` passes on
  x-boss today (B490 REPORT: `.scratch/landed/` or the ticket log).
- x-boss holds 2 runs at once; adding a check must not make a release wait longer than it does now: put the new check
  where a slot is free when the others finish, or on x-left, and say which with the run times you measured.

## Do

1. Add the late-save check, `"save-editor|<host>|--selftest-save-editor-attributes --devsave=108 --assume-focus"`
   (pick the host by measured slot use; give the reason in a comment, as the other entries do).
2. Make the end table agree with the verdict: a check that `menu_open_verdict` (or any later verdict) turned into a
   WARN shows as WARN in the table, with the same short reason, never as FAIL. Fix the class: one place decides a
   check's final state and both the summary file and the table read it.
3. Tests that fail first in `tools/tests/` (shell, like test_release_menu_open.sh): the table shows WARN after a
   confirmed timing flake, FAIL after a real failure, and the new check appears in the list and in the table.
4. docs/dev-tools.md (the release checks section): the new check and the WARN rule.

## Checks

- `bash tools/tests/test_release_menu_open.sh` and your new test file(s), all PASS; `bash -n tools/release.sh`;
  `shellcheck tools/release.sh` if installed (no new warnings).
- One live run of only the new check through `tools/xleft.sh --host x-boss run --headless ...` with
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/release-checks-2`, developer save 108 only; quote its PASS line and seconds.
- Never run `tools/release.sh` itself (the lead's hourly job owns it); no `--publish`.
- No Unity/EditMode filter needed (shell only); `python3 -I tools/check-test-filter.py` is not needed.

Runner: DeepSeek-Flash (trial); glm54 or Opus-medium review.
