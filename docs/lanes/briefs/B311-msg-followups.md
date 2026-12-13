# B311 msg-followups: pin the voice-hold drop, no stale voice length, a sturdier msg-skip self-test

## Why

The B307 review (voice-hold-scope, landed 5dc23610f) left three small follow-ups in `docs/lanes/BACKLOG.md`
(the B307 note):

- (a) No test pins the per-tick drop in `on_control_message_window`
  (`native/ffx-unity-core/src/msg_skip.rs`). That drop now uses the full `is_dialogue_window` and is sticky. A
  transient flicker of one field mid-window ends B98 fast-dismiss for that window.
- (b) `voice_x1_ms(win, closed=false)` on an inactive slot falls back to `last_closed[win]`, which can be an old
  line from another room or load (`msg_skip.rs` around line 159).
- (d) The B98 msg-skip self-test (`Runtime/SelfTests/MsgSkipTest.cs`) sends a 50 ms double press. On a busy box the
  two presses can merge into one edge, and the test fails for no real reason.

## Do

1. **(a) Pin the drop.** Add native unit tests that drive `on_control_message_window` (or the rule it calls) with
   built eligibility states.
   - The menu bit, the bank and a choice window each drop the hold.
   - State 2 and the normal pad handler keep it.
   - Then decide whether the drop should stay sticky or be re-checked per press. Pick the rule that can't skip or
     speed anything the game wouldn't, and say why in the report. Change the code only if the test shows the sticky
     drop loses a real fast-dismiss.
2. **(b) No stale voice length.** `voice_x1_ms` with `closed=false` on an inactive slot returns -1. Also clear
   `last_closed` on a room change and on a load, if a clean hook exists for both. Unit-test both.
   - Check the only C# caller (`MsgPagesTest`) still works with -1.
3. **(d) Sturdier double press.** In `MsgSkipTest`, hold each press for two updates (or until the game has read it)
   instead of 50 ms of wall time, so a slow frame can't merge the presses. Keep what the test proves the same.

## Tests

- `tools/native.sh clippy`, `tools/native.sh test linux` (the new msg_skip tests, and the whole core suite).
- `tools/native.sh build linux`, `tools/native.sh install-unity linux`.
- `tools/unity.sh check`; `tools/unity.sh test EditMode "MsgPages|MessageSkip|MessageView|NativeExports"`.
- Each new test must fail without its change. Revert each change once and note which tests fail.

## Checks (live, on x-left)

From your own build (`tools/unity.sh build`, then `tools/xleft.sh sync`):
- the B98 msg-skip self-test on devsave 27 PASS, three runs in a row;
- the B294 message-pages self-test PASS.

Read each self-test's flags from its source or `docs/dev-tools.md`.

## Report

Write `.scratch/msg-followups/REPORT.md`:
- line 1 is `ready <sha>` or `blocked <sha>`;
- then each item's change, the sticky-or-not decision and why, the mutations and the live runs.

Commit it with `git add -f`, last, and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first.
- Work only in `/data/projects/ffx-unity-wt/msg-followups`. Never edit the main tree, never push, never run
  `tools/wt.sh land`.
- **Players:**
  - Only through `tools/xleft.sh`, with `--host x-left` and
    `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/msg-followups`.
  - Developer saves only; never `.scratch/owner-*` saves or `~/.config/unity3d/`.
  - Never touch windows on this machine's desktop.
  - Clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git. The game folder, `upstream/`, ffx-rust and Steam are read-only.
- **Processes:**
  - Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started.
  - Long jobs run in the background; wait on their exact PID in the foreground. Never end your turn to wait.
  - A progress build may hold the build lock: queue behind it, never break it.
- Before each commit:
  - restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`;
  - `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
