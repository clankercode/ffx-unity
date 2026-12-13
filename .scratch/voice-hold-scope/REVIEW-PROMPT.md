# Review and fix B307 voice-hold-scope (high effort)

You own the independent review of lane B307 `voice-hold-scope`: the worktree
`/data/projects/ffx-unity-wt/voice-hold-scope` (branch `lane/voice-hold-scope`). The implementer (agy, Gemini 4
Neon) reported `ready a2fd00367`; its report is `.scratch/voice-hold-scope/REPORT.md`; the brief is
`docs/lanes/briefs/B307-voice-hold-scope.md`. The diff, `git diff ffxu-dev...a2fd00367` (+633/-84):
- native `msg_skip.rs`: B294's ×2 voice hold now applies only to dialogue windows (`is_dialogue_window`, shared by
  `is_eligible`, `on_control_message_window` and `voice_hold_allowed`): not in battle, menus, tutorials (dummy
  controller, non-zero ATEL bank), movie subtitles, choices or number entry, and never while the cutscene skip runs;
- a new C ABI `ffxu_message_voice_x1_ms` (`ffx_unity_msg_skip.h`, `abi/msg_skip.rs`, `FfxGame.MsgSkip.cs`) giving a
  window's ×1 voice time (`voice_end_ticks / 30`, capped at 4 s), with `Slot::note_voice_end` / `last_closed`;
- `MsgPagesTest.IsFastPage` judges voiced lines against their own ×1 voice time, not `--pages-min-ms`.

## Do

1. **Scope.** B294 made each voiced line stay up at ×2 as long as at ×1 (owner check 273). Check the new predicate
   still holds every story dialogue window, including voiced lines in field scenes with a menu flag set by a script,
   NPC talk, and windows opened while `ATEL_BANK` is non-zero for a reason other than a tutorial. Say which real
   windows lose the hold, if any. Check `is_eligible` and `on_control_message_window` (B98/B294 page skipping) did not
   change behaviour by sharing the predicate: the B294 message-page rules and B98 msg-skip must still hold.
2. **The new ABI.** Struct/return sizes match on both sides; bounds on every read; the cap; no stale value after a
   window closes or a room/load changes; read-only of game memory; nothing per frame when the self-test is off.
3. **Cutscene skip.** The B294 review fix 39a95668a (voice hold doesn't slow the skip) still holds.
4. **Tests.** Each new test fails without its change: run one mutation yourself. Rerun the gates yourself.
5. Fix what you find, each as its own commit with a test.

## Checks

- `tools/native.sh clippy`; `tools/native.sh test linux -p ffx-unity-core msg_skip`; `tools/native.sh install-unity`;
  `tools/unity.sh check`; `tools/unity.sh test EditMode "MsgPages|MessageSkip|MessageView|NativeExports|Tutorial"`.
- Live from the head you review (`xleft.sh sync` after a fresh player build): devsave 6
  `--selftest-msg-pages --speed=2 --msg-trace`, devsave 6 `--selftest-cutscene-skip --msg-trace`, and one menu or
  tutorial window with a voice at ×2 showing no `VOICE_HOLD`.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/voice-hold-scope-review tools/xleft.sh sweep 7 15 27` stays exact.

## Finish

Write `.scratch/voice-hold-scope/REVIEW.md`:
- line 1 is the verdict: `land`, `land with follow-ups` or `not ready`;
- line 2 is `reviewed head <sha>`;
- then findings, fixes with commits, checks, cost, follow-ups, and an owner-check text.

Commit it last (`git add -f` for REVIEW.md only; no pictures, clips or logs in git) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Commit each working step. After any code change: `free -g` (wait while under 10 GB), then the checks.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/voice-hold-scope-review`.
  Developer saves only; never `.scratch/owner-*` saves or `~/.config/unity3d/`. `--exclusive` at most 300 s,
  windowed. While ffx-multiplayer HOLDS, only one FFXU x-boss player runs at a time: prefer `--host x-left`. A
  release (165) is running now; don't hold x-boss for long. Never touch windows on this machine's desktop. Clean both
  boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git. The game folder, `upstream/`, ffx-rust and Steam are read-only.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, `python3 -I tools/check-privacy.py`, commit, with no attribution.
- Never push, never run `tools/wt.sh land`, never edit the main tree. If `ffxu-dev` moves, merge it (keep both sides).
- Processes: never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in the
  background; wait on their exact PID and keep working. Never end your turn to wait.
