# B567 bugreport-gate-flake: the menu-open bug-report frame gate fails on unchanged code

The release check `menu-open` (`--selftest-pc-menu-bench`, `unity/FFXUnity/Assets/FFXU/Runtime/SelfTests/PcMenuBench.cs`
~line 571) fails `bug_report longest_ms > ReportGateMs (18)` on builds whose game code did not change:

- release 261 try 1: longest_ms 26.36 (x-boss, retry passed);
- release 262 try 2: 18.26 (x-boss, after try 1 failed open_cold 6.61 > 6);
- a confirm run alone on x-left `--exclusive`: 24.39 (key_ms 15.15, dump_ms 7.60, p95 16.1, p99 24.4);
- release 262 try 3: 14.55, PASS.

Build 262 has no `unity/` or `native/` change from 261. Logs (read only; copy into your `.scratch/`):
`/data/projects/ffx-unity/.scratch/release-262-try2/menu-open*.log`, `.scratch/release-262/menu-open.confirm-manual.out`,
`.scratch/xleft/20261220-015354-696005.log`, `.scratch/release-261/menu-open*.log` (all under the main tree).

## What is known

- B129 ui-hitches added the gate; B140 bugreport-frame takes the box's hold out of `longest_ms` (`box_hold_ms`).
- The longest frame lines up with `key_ms` (the key-press frame, ~15 ms) and `dump_ms` (~7.6 ms) in the failing runs;
  in passing runs key_ms is ~5 ms. Find out what that frame does (screenshot read-back? map still? first-use JIT or
  glyphs? GC is disabled during the bench) and why it varies 3x between runs on the same box.
- `tools/release.sh` `menu_open_verdict` (~line 438) only confirms/excuses the open_cold/open_warm timing gates; a
  bug_report timing failure is never confirmed and always fails the release.

## Do

Fix the class, not the instance:
1. Measure first: run the bench several times on x-left `--exclusive` and on x-boss, with the existing
   `--pc-menu-alloc-trace`, and name the work in the slow frame (profiler markers already printed as
   `ffx pc-menu slow:`/`trace:` lines; add one for the report frame if missing).
2. If it is real one-off work on the report's key frame (first-use cost), move it off that frame (warm it before the
   bench's report step the same way the menu open is warmed, or do it on a worker) so the player never sees it. If it
   is box noise, make the gate measure the report's own work (as B140 did for holds) rather than raise the limit.
3. Only if the gate stays timing-only and noisy after that: let `menu_open_verdict` treat a timing-only bug_report
   failure like the open gates (confirm once on x-left `--exclusive`, a pass is a logged flake). Keep that change
   small; B566 is editing `tools/unity.sh` (not `release.sh`), so conflicts should be few, but merge `ffxu-dev` before ready.
4. Tests: an EditMode test for any gate-logic change; the release-check shell tests if `release.sh` changes.

## Checks

`tools/unity.sh check`, `tools/unity.sh test EditMode "PcMenu|UiOrder|BugReport"` (check the filter with
`tools/check-test-filter.py`), then 5 bench runs on x-left `--exclusive` and 5 on x-boss with the final player: list
key_ms/longest_ms per run in REPORT.md. All must pass the 18 ms gate.
