# Review and fix B313 selftest-retaps (glm-5.4)

You own the independent review of lane B313 `selftest-retaps`: the worktree
`/data/projects/ffx-unity-wt/selftest-retaps` (branch `lane/selftest-retaps`). The implementer (agy, Gemini 4 Neon)
reported `ready 53d26920a` (report commit 925446188); its report is `.scratch/selftest-retaps/REPORT.md`; the brief is
`docs/lanes/briefs/B313-selftest-retaps.md`. The diff is `git diff ffxu-dev...53d26920a` (48 files, +858/-221):
`GameInput.IsScanTapBusy`/`TapUpdatesIfIdle`, `GameHost.TapUpdatesIfIdle`, `SelfTestInput.TapIfIdle` and a guard in
`ScanTapRetry.TryTap`, then 41 self-tests moved to `TapIfIdle`, plus `Tests/EditMode/SelfTestRetapGuardTests.cs`.

You must not read image files. This lane has no visible change.

## Do

1. **Same proof.** For a sample of at least 10 converted self-tests (include StatusPage, AeonPages, MenuLines,
   ItemsPage, PartyPicker, Arena, Shop, SphereGrid, OpsCameras and PopIn), read the old and new code and check that
   each test still proves what it did. Look for:
   - a cooldown timer that now never resets, or resets before the tap is really sent;
   - a loop that waited for the tap and now spins without one (a stuck test);
   - a `TapUntil` that gives up too early;
   - a place where two presses were meant, now merged into one.
2. **The guard itself.** Is `IsScanTapBusy` true in every state where a new tap would merge with the last one
   (queued, held, releasing, wall-timed tap)? Is it false again once the game has read the press, so a paused game
   still gets its retry? Does `GameInput` stay allocation-free and thread-safe as before? Does any player-facing
   (non-self-test) code path change?
3. **The source-scan rule test.** Does it really catch a raw timed `host.TapUpdates` re-tap in a new self-test?
   Add one to a scratch copy and run it to confirm the test fails, then remove it. Does it give false failures on
   deliberate double presses (`MsgSkipTest`)?
4. **PopIn.** The report says `--selftest-popin --devsave=8` fails both at ×1 (a 90 s stage limit in the bsyt00
   cutscene) and at ×2 (`n112#1 placed after the room's first frame`), and calls both pre-existing. Run the same two
   commands on a player built from `ffxu-dev` (the commit this lane branched from, 590dfa27d's parent) and from
   53d26920a, and say whether each failure is old or new. If new, fix it.
5. Fix what you find, each as its own commit with a test where one fits. The report's follow-up (timed re-taps in
   self-tests outside `Runtime/SelfTests/`) stays a follow-up unless it is a few lines.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "SelfTest|StatusPage|PauseFocus|CutsceneSkip"`.
- Live from the head you review (fresh build, `xleft.sh sync`, `--host x-left`): status page, cloister manual and
  msg-skip self-tests PASS once each, plus the PopIn comparison above.

## Finish

Write `.scratch/selftest-retaps/REVIEW.md`:
- line 1 is the verdict: `land`, `land with follow-ups` or `not ready`;
- line 2 is `reviewed head <sha>`;
- then findings, fixes with commits, the PopIn old/new answer, checks and follow-ups.

Commit it last (`git add -f` for REVIEW.md only; no logs in git) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Commit each working step. After any code change: `free -g` (wait while under 10 GB), then the checks.
- **Players:**
  - Only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/selftest-retaps-review`.
  - Developer saves only; never `.scratch/owner-*` saves or `~/.config/unity3d/`.
  - Never touch windows on this machine's desktop.
  - Clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git. The game folder, `upstream/`, ffx-rust and Steam are read-only.
- Before each commit:
  - restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`;
  - then `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
- Never push, never run `tools/wt.sh land`, never edit the main tree. If `ffxu-dev` moves, merge it (keep both
  sides).
- Processes:
  - Never `pgrep -f`, `pkill -f` or `killall`, not even read-only. Stop only PIDs you started and recorded
    (`$!`); wait on exact PIDs.
  - Long jobs run in the background; wait on their exact PID and keep working. Never end your turn to wait.
  - A release build (`tools/release.sh`) may hold the build lock for a while: queue behind it, never break it.
  - Batch tool calls; never poll in short loops (the model provider rate-limits).
