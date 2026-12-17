land with follow-ups
reviewed head e0ce0db6c

# B493 menu-open-confirm: review (Opus, medium)

Reviewed `git diff ffxu-dev...HEAD` (ffxu-dev 30112a9cb already merged; ready 77f895db5, lane head 348b3edcc).

## Findings

1. **Fixed: the confirm read only the last try.** The brief says confirm "when both x-boss tries failed **only** the
   open timing gate". `menu_open_verdict` looked only at the second try's FAIL line. So a first try that failed an
   idle heap gate, crashed, stalled or brought back no log, followed by a timing-only retry, got a confirm. A pass
   there turned a real regression into rc 0 and a flake line. Red test first: `case 3 (idle, then timing): rc 0,
   want 1`. Fix: the confirm also needs `menu-open.try1.log` to carry a timing-only FAIL line. Otherwise the summary
   says `-- menu-open: FAIL (... the first try failed otherwise; no confirm): the release fails`.
   The busy/held WARN paths still come first and still read the last try alone, as they did before this lane.
2. **Fixed with it: a stale `try1` log.** A first try that brings back no log copies none, so a `menu-open.try1.log`
   left by an earlier attempt at the same build number could pass the new check. `run_check` now removes
   `menu-open.try1.{out,log}` at the start, next to the lane's `confirm.*` removal. The test plants a stale
   timing-only try1 log and adds a `missing` (no-log) first try. Without the removal it fails:
   `case 3 (missing, then timing): rc 0, want 1`.
3. Checked, no change needed:
   - `set -e`: `menu_open_verdict` runs as the left side of `&&`, so errexit is off inside it, and every grep/sed
     pipeline ends in `|| true`.
   - The xleft command: `--host x-left run --exclusive --timeout 150` with the brief's arguments plus
     `--pc-menu-alloc-trace`. It is windowed and ≤ 300 s, which `--exclusive` needs. `FFXU_XLEFT_DIR=$box` is
     exported, so it uses the player this release synced. `FFXU_LOG_SCAN=off` matches the checks, and the lane
     runs log-scan itself.
   - Files: `menu-open.confirm.{out,log,scan}` are kept under `$keep` and removed per check and per call. The log
     comes from this run's own `Log:` line and is moved, so a PASS line from another run or check cannot be read.
   - Pass rule: exit 0 + PASS line + no FAIL line + log-scan not 1. A crash after PASS gives a non-zero exit, so
     it is not a pass.
   - The flakes.txt line has the same shape as the native/EditMode lines (`date -Is` + `<kind> flake (...)`).
   - `.secs` is now written after the verdict, so the step table includes the confirm.
4. The test sources the real functions with `sed` and does not copy them. The fake `xleft.sh` covers PASS, FAIL,
   crash, timeout, silent, noisy (log-scan) and missing, and keeps the real script's `--exclusive`/headless
   refusals. The lane's red-first run is confirmed: against ffxu-dev's release.sh the test stops at
   `case 1 (timing): rc 1, want 0`.
5. The docs/dev-tools.md sentence matches the behaviour, and its "both tries" wording now holds.

## Fixes (commits)

- e0ce0db6c review(menu-open-confirm): confirm only when both tries failed only the open gate; drop a stale try1 log

## Checks (final tree)

- `bash -n tools/release.sh`: ok. shellcheck is not installed.
- `bash tools/tests/test_release_menu_open.sh`: PASS (7 cases; case 3 gained 4 first-try variants).
- `bash .scratch/menu-open-confirm/mutations.sh`: 14 mutations, 0 not caught. Plus the 2 review mutations above
  (remove the try1 gate, remove the stale-try1 cleanup): both caught.
- `bash tools/tests/test_xboss_hold_queue.sh`: PASS (15 cases). Its "Killed" line is the SIGKILL case's own worker.
- `bash tools/tests/test_xleft_tmc_retry.sh`: PASS.
- Not run, as the brief says: tools/release.sh, Unity, any player.

## Follow-ups

- The lane's own follow-ups still hold. The end-of-release table prints x-boss's `ffx selftest: FAIL` line under a
  WARN'd menu-open. A confirm can wait behind shared x-left runs for the GPU lock (a delay, not a failure).
- Nothing live has run yet. The first hourly release that trips the gate on a quiet x-boss is the live check:
  read its `.scratch/release-NNN/menu-open.summary`.
