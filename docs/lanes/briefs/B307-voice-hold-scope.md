# B307 voice-hold-scope: two follow-ups from B294 dialogue-pages' review

B294 `dialogue-pages` landed 15bab781f (Opus-high review: land with follow-ups). Its review is
`/data/projects/ffx-unity/.scratch/landed/dialogue-pages/REVIEW.md` (read "Findings" and "Follow-ups" 1 and 2). This
lane does follow-ups 1 and 2. Follow-up 3 (×2 story time) is the owner's call: leave it alone.

## Do

1. **Scope the voice hold.** Today the hold (native `msg_skip`, `voice_hold_allowed`) holds any active window with a
   voice heard, menus and tutorials outside battle included. Limit it to the same eligible dialogue windows the
   per-page rule uses (the `MENU_MAIN_MASK` / tutorial checks the per-page lock already makes): one shared
   predicate, not a second copy. Keep the B294 review's rules: no hold in battle, none while the cutscene skip runs,
   a hand-picked speed keeps it. A native test for each case (dialogue held; menu not held; tutorial not held;
   battle not held; skip not held), each failing without its change; one mutation you run yourself.
2. **`MsgPagesTest` judges voiced lines right.** It counts a voiced line as FAST when the game closes it because its
   voice ended. Compare against the line's ×1 time (updates/30) instead of `--pages-min-ms`, or skip lines the game
   closes by voice end, so a correct voiced run PASSes. Add a test for the judging rule.

## Checks

- `tools/native.sh clippy`; `tools/native.sh test linux -p ffx-unity-core msg_skip`; `tools/native.sh install-unity`;
  `tools/unity.sh check`; `tools/unity.sh test EditMode "MsgPages|MessageSkip|MessageView|NativeExports"`.
- Live once on x-boss hidden or x-left: the B294 page test on developer save 6 at ×2 PASSes with voiced lines
  (see the review for the exact `--selftest` options), and the cutscene skip time on devsave 6 is no slower than
  the review's 9.23 s.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/voice-hold-scope tools/xleft.sh sweep 7 15 27` stays exact.

## Report

`.scratch/voice-hold-scope/REPORT.md`: line 1 `ready <sha>` or `blocked <sha>`; each item: cause, change, tests
(each failing without its change), mutation, live results, sweep. Commit it with `git add -f`, last, and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Work only in `/data/projects/ffx-unity-wt/voice-hold-scope`. Never edit the main tree, never push, never run
  `tools/wt.sh land`.
- Players only through `tools/xleft.sh` with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/voice-hold-scope`; developer
  saves only, never `~/.config/unity3d/` or `.scratch/owner-*`; `--exclusive` ≤300 s, windowed; clean both boxes
  after (`--host x-left clean --all`, then `--host x-boss`). After a native change run `tools/native.sh
  install-unity` before building a player.
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded. Long jobs in the background;
  wait on the exact PID and keep working.
- Nothing derived from the game goes into git. Before each commit restore re-saved `Assets/FFXU/Settings/*.asset`,
  `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`; then `git add`, `python3 -I tools/check-privacy.py`,
  commit, with no attribution.
- If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
