# Review and fix B310 battle-win-gate (high effort)

You own the independent review of lane B310 `battle-win-gate`: the worktree
`/data/projects/ffx-unity-wt/battle-win-gate` (branch `lane/battle-win-gate`). The implementer (agy, Gemini 4 Neon)
reported `ready 5b1fb4f5e` (report commit 99e658627); its report is `.scratch/battle-win-gate/REPORT.md`; the brief is
`docs/lanes/briefs/B310-battle-win-gate.md`. The diff, `git diff ffxu-dev...99e658627` (13 files, +500/-58):
- C#: `FfxGame.IsDevBuild` (`FFXU_RELEASE && !UNITY_EDITOR`), `FfxGame(bool allowDevBattleWin)`,
  `TryRequestBattleWin`, `ffxu_enable_dev_battle_win` called before `ffxu_start`; `GameHost` passes
  `BuildFlavor.IsDev`;
- native: a fail-closed `DEV_BATTLE_WIN` flag in `game.rs`, `battle::check_win_battle_allowed`,
  `win_battle(mem, dev_allowed)`, the new export in `abi/core.rs` and `ffx_unity_core.h`;
- `StatusPageSelfTest`: a stall check plus a wider stage limit in place of the 10 s and 5 s limits;
- tests in `BattleUiTests.cs`, `StatusOverdrivePageTests.cs` and native unit tests.

## Do

1. **The gate is real and has no way round it.**
   - In a release player (`FFXU_RELEASE=1`), can anything still force a win? Check:
     - every `RequestBattleWin` caller and any other path to `ffxu_request_battle_win` or `win_battle` (F12/F9 panels,
       the dev HTTP or command hooks, `--battle-win`, the request queue, Lua mods in `Runtime/Modding`, editor-only
       code);
     - whether release C# can still reach `ffxu_enable_dev_battle_win`.
   - The native flag:
     - Is it process-global? If so, does it outlive a game and get re-set for the next one (title return, "Game
       stopped" → new player, the editor's domain reloads)?
     - Is it safe across threads, and fail-closed by default?
     - Is `BuildFlavor.IsDev` the same rule as `FfxGame.IsDevBuild`? If two definitions of "dev" can disagree, make
       it one.
   - The ABI:
     - header, Rust and C# signatures match;
     - `NativeExportsTests` lists the new export;
     - an older native library without the export fails closed, not open.
2. **Dev builds still work.** Progress builds are dev (`tools/release.sh` leaves `FFXU_RELEASE` unset).
   `--battle-win`, the F-key shortcut and every self-test that forces a win must behave as before. Check the
   multipart-battle path (B92), which wins several times in one run.
3. **Status self-test waits.**
   - A slow box must pass.
   - A real hang must still fail with a message naming the stage, and the failure must come before the self-test's
     own outer limits.
   - No other self-test may change because of it.
4. **Tests.**
   - Each new test must fail without its change. Run one mutation of your own; the native gate is the most
     important one.
   - Rerun the gates yourself.
5. Fix what you find, each as its own commit with a test where one fits.

## Checks

- `tools/native.sh clippy`, `tools/native.sh test linux`, `tools/native.sh build linux`,
  `tools/native.sh install-unity linux`.
- `tools/unity.sh check`;
  `tools/unity.sh test EditMode "BattleWin|BattleUi|StatusPage|StatusOverdrive|Cloister|Multipart|NativeExports"`.
- Live from the head you review (fresh player build, `xleft.sh sync`, `--host x-left`):
  - `--devsave=7 --battle-win` still wins;
  - `--selftest-status-page --devsave=7 --assume-focus` PASS;
  - one multipart or forced-win self-test PASS.
- One release-flavoured player check, if `tools/unity.sh` can build one with `FFXU_RELEASE=1` in reasonable time.
  `--battle-win` must be refused there, with a log line that says so. If it can't, say why and prove it in EditMode.

## Finish

Write `.scratch/battle-win-gate/REVIEW.md`:
- line 1 is the verdict: `land`, `land with follow-ups` or `not ready`;
- line 2 is `reviewed head <sha>`;
- then findings, fixes with commits, checks and follow-ups.

No owner check is needed (dev tooling and safety).

Commit it last (`git add -f` for REVIEW.md only; no pictures, clips or logs in git) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Commit each working step. After any code change: `free -g` (wait while under 10 GB), then the checks.
- **Players:**
  - Only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/battle-win-gate-review`.
  - Developer saves only; never `.scratch/owner-*` saves or `~/.config/unity3d/`.
  - `--exclusive` at most 300 s, windowed. Prefer `--host x-left`.
  - Never touch windows on this machine's desktop.
  - Clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git. The game folder, `upstream/`, ffx-rust and Steam are read-only.
- Before each commit:
  - restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`;
  - then `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
- Never push, never run `tools/wt.sh land`, never edit the main tree. If `ffxu-dev` moves, merge it (keep both
  sides).
- Processes:
  - Never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded.
  - Long jobs run in the background; wait on their exact PID and keep working. Never end your turn to wait.
  - A release build (`tools/release.sh`) may hold the build lock for a while: queue behind it, never break it.
