ready 77f895db5

B493 menu-open-confirm: `tools/release.sh` now confirms a timing-only menu-open failure on x-left itself. Commits: test
(red first), code, docs, ffxu-dev merge, then this report.

**Changed**
- `tools/release.sh`: new `menu_open_verdict`. The busy and held WARN paths stay first and run no confirm. Timing-only
  on a quiet, unheld box: `tools/xleft.sh --host x-left run --exclusive --timeout 150 -- --selftest-pc-menu-bench
  --devsave=7 --language=en --assume-focus --pc-menu-gate-ms=6 --pc-menu-alloc-trace`. A pass gives
  `-- menu-open: WARN (x-boss open gate failed twice; confirmed on x-left --exclusive: PASS, cold X ms, warm Y ms)`,
  one `flakes.txt` line and rc 0. A FAIL, crash, timeout, missing PASS line or repeated exception keeps rc 1; the
  summary says which. `check_result_lines` is the summary's grep, extracted. Stale `menu-open.confirm.*` files are
  dropped per check; `menu-open.secs` follows the verdict, so the step table counts it.
- `tools/tests/test_release_menu_open.sh`: sources the three functions; a stand-in `xleft.sh`, the real `log-scan.py`.
- `docs/dev-tools.md`: the release section's menu-open text.

**Commands and results** (final tree, ffxu-dev merged)
- `bash -n tools/release.sh` and `bash -n tools/tests/test_release_menu_open.sh`: ok.
- `bash tools/tests/test_release_menu_open.sh`: `release menu-open test: PASS (7 cases)`. Red first on the unchanged
  script (case 1: rc 1, want 0).
- `bash .scratch/menu-open-confirm/mutations.sh`: `14 mutations, 0 not caught`.
- `shellcheck tools/release.sh`: not run (not installed here).
- `bash tools/tests/test_xboss_hold_queue.sh`: PASS (15 cases); `bash tools/tests/test_xleft_tmc_retry.sh`: PASS.
- `tools/xleft.sh --host <box> clean --all` on x-left and on x-boss: `Nothing on the box` each.
- Not run, by the brief: Unity, any player, `tools/release.sh` itself.

**Decisions**
1. A confirm passes only as any check's run must: exit 0, a PASS line, no FAIL line, log-scan not FAIL (lane B130).
2. Timing-only is judged on the last try's FAIL line alone; the confirm reruns every gate.
3. The confirm needs x-left among the synced hosts: with `FFXU_RELEASE_BOX=x-boss` the release fails as before, and
   the summary says why.

**Not verified**: no live confirm has run. The first hourly release that trips the gate on a quiet x-boss is the live
check (`.scratch/release-NNN/menu-open.summary`).

**Follow-ups**
- The end-of-release table still prints the x-boss `ffx selftest: FAIL` line under a WARN'd menu-open (as it did for
  the busy WARN).
- A confirm can wait behind shared x-left runs for its GPU lock (`xleft.sh` behaviour): a delay, never a failure.
- The cold-open cost itself and x-boss's load detection are out of this lane (brief).

**Lua**: nothing exposed (release tooling).

**Left in `.scratch/menu-open-confirm/`**: PROMPT.md, mutations.sh, this report.
