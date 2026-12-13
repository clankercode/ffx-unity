# Review and fix B311 msg-followups (high effort)

You own the independent review of lane B311 `msg-followups`: the worktree
`/data/projects/ffx-unity-wt/msg-followups` (branch `lane/msg-followups`). The implementer (agy, Gemini 4 Neon)
reported `ready 1d406d13b` (report commit ac1befbcd); its report is `.scratch/msg-followups/REPORT.md`; the brief is
`docs/lanes/briefs/B311-msg-followups.md`. The diff, `git diff ffxu-dev...ac1befbcd` (11 files, +563/-49):
- native `msg_skip.rs`: tests that pin the per-tick drop in `on_control_message_window` (kept sticky);
  `voice_x1_ms(win, closed=false)` returns -1 for an inactive slot; `last_closed` cleared from hooks chained on
  `TK_INIT_SCENE` and the load jump; ABI/header/C# doc changes;
- `MsgPagesTest`: `PollVoice`/`SawVoice` and `ResolveClosedVoiceX1Seconds` for the -1 case;
- `MsgSkipTest`: update-paced `TapUpdates(ConfirmScan, 2)` double press via `DoublePressState`;
- EditMode tests in `MsgPagesTests.cs` and `MsgSkipTests.cs`.

## Do

1. **(a) The sticky drop.** Do the new tests really drive `on_control_message_window` with the menu bit, the bank
   and a choice window, and keep the hold for state 2 and the normal pad handler? Is "keep sticky" right: can the
   sticky drop ever skip or speed anything the game itself wouldn't, and can a non-sticky rule? Check the report's
   reasoning against the code.
2. **(b) No stale voice length.**
   - The new hooks: are `TK_INIT_SCENE` and the load-jump hooks chained (the old handler still runs, in the same
     order), installed once, and safe on every room change and every load path (title Load, F12 load, load-anywhere
     B148, battle return)? Could clearing `last_closed` there race with a window that closes in the same update?
   - Every caller of `voice_x1_ms` (native, C#, Lua, dev panels, self-tests) handles -1. Grep for them all.
   - ABI: header, Rust and C# agree; `NativeExportsTests` still pass.
3. **(d) Double press.** `TapUpdates(…, 2)`: two distinct edges at normal and slow frame rates; the press is not
   held so long the game reads it as a held key; Line 2's close still proves the same thing the B98 test proved.
   `--msg-skip-double-ms` still means something or is documented as ignored.
4. **Tests.** Each new test fails without its change: run one mutation of your own (the `last_closed` clear or the
   -1 return). Rerun the gates yourself.
5. Fix what you find, each as its own commit with a test where one fits.

## Checks

- `tools/native.sh clippy`, `tools/native.sh test linux`, `tools/native.sh build linux`,
  `tools/native.sh install-unity linux`.
- `tools/unity.sh check`; `tools/unity.sh test EditMode "MsgPages|MsgSkip|MessageSkip|MessageView|NativeExports"`.
- Live from the head you review (fresh player build, `xleft.sh sync`, `--host x-left`): the B98 msg-skip self-test
  on devsave 27 PASS twice, and the B294 message-pages self-test PASS once (flags in the report).

## Finish

Write `.scratch/msg-followups/REVIEW.md`:
- line 1 is the verdict: `land`, `land with follow-ups` or `not ready`;
- line 2 is `reviewed head <sha>`;
- then findings, fixes with commits, checks and follow-ups.

Say whether an owner check is needed (probably not: tests and a stale-value guard).

Commit it last (`git add -f` for REVIEW.md only; no pictures, clips or logs in git) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Commit each working step. After any code change: `free -g` (wait while under 10 GB), then the checks.
- **Players:**
  - Only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/msg-followups-review`.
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
