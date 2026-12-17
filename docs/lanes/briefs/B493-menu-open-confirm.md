# B493 menu-open-confirm: release.sh confirms a timing-only menu-open failure on x-left by itself

Build 227's release (2026-12-17) failed only the `menu-open` check on x-boss: open_cold menu_ms 6.37 > 6.0 on both
tries, while another lane's live runs were loading x-boss (1-minute load under 16, so `xboss_busy` did not excuse it).
The lead then ran by hand what `release.sh` already prints as its hint, and it passed (cold 3.71 ms, warm 1.81 ms):

    tools/xleft.sh --host x-left run --exclusive --timeout 150 -- --selftest-pc-menu-bench --devsave=7 \
      --language=en --assume-focus --pc-menu-gate-ms=6 --pc-menu-alloc-trace

and then wrote the pass marker by hand (as in build 209). The owner's rule (2026-12-16): flaky tests never block a
progress build; rerun the failure alone, and if it passes, release and log the flake.

## Do

In `tools/release.sh`'s `run_check` (the `menu-open && rc != 0` block):

1. When both x-boss tries failed **only** the open timing gate (the existing `open_(cold|warm) menu_ms=` test, not
   `idle_|navigate_|timed out|did not`) and the box was not found busy, run the confirm above on x-left
   (`--exclusive`, same player already synced there, its own output file `$keep/menu-open.confirm.out` and log).
2. If the confirm passes (`ffx selftest: PASS`), write a WARN line to the summary
   (`-- menu-open: WARN (x-boss open gate failed twice; confirmed on x-left --exclusive: PASS, cold X ms, warm Y ms)`),
   append one line to `$keep/flakes.txt` (as the EditMode rerun does), and set `rc=0`.
3. If the confirm fails, or crashes, or times out, keep `rc` as it was (the release fails) and say so in the summary.
4. Keep the existing busy/held WARN path as it is (it stays first).
5. Update `docs/dev-tools.md`'s release section (the menu-open sentence) to describe the confirm.

## Tests

The release script has shell tests under `tools/tests/` (e.g. `test_xleft_tmc_retry.sh`, `test_build_locks.sh` and follow their
pattern: stub `tools/xleft.sh` with a fake that prints canned output). Add cases that fail first:
- timing-only failure + confirm PASS → rc 0, WARN line, flakes.txt line;
- timing-only failure + confirm FAIL → rc 1;
- idle/heap failure → no confirm run, rc 1;
- busy x-boss → the existing WARN, no confirm run.
If no such harness exists, factor the decision into a small function you can source and test from a new
`tools/tests/test_release_menu_open.sh`, with the fake xleft.sh.

## Checks

- `bash -n tools/release.sh`; the new test script; `shellcheck tools/release.sh` if installed (no new warnings).
- No Unity work, no player runs: this is shell only. Don't run `tools/release.sh` itself (it takes the build lock and
  builds; the lead's next hourly release is the live check).

## Not this lane

The cold-open cost itself (6.37 vs 5.99 ms in 226) and x-boss's load detection.
