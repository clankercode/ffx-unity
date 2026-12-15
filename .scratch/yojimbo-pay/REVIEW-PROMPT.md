# Review and fix B374 yojimbo-pay (agy Gemini 4 Neon, high)

You own the independent review of lane B374 in `/data/projects/ffx-unity-wt/yojimbo-pay` (branch
`lane/yojimbo-pay`). The implementer reported `ready 411e59b80`; its report is `.scratch/yojimbo-pay/REPORT.md`
(logs and pictures beside it); the brief is `docs/lanes/briefs/B374-yojimbo-pay.md`. The diff is
`git diff ffxu-dev...HEAD` (19 files: native `ffxu_battle_gil_input`, `FfxGame.Battle`, `GilEntry`, `GilPanel`,
`BattleMenuView`, `GilSelfTest`, styles, tests).

The lane's cause: FFXU drew the battle gil window (Pay 0x16, Bribe/Spare Change 0x15) as one "Gil" row; a click or
Enter confirmed the amount the game held, 0 when the window opens, and the game treats 0 as dismissing Yojimbo. The
fix draws the digits with ▲/▼ per digit, Max/Clear/Pay/Back, reaches mouse targets by tapping the game's own arrows,
sends Confirm only when the game holds the shown amount and it is above 0, and holds back a key/pad Confirm at 0.

## Do

1. Merge `ffxu-dev` into the lane if it is behind, and commit the merge.
2. **Native.** `ffxu_battle_gil_input` reads 8 words of the game's gil entry: check the offsets against the game
   (read-only: ffx-rust, upstream), that it is safe when no entry is open (no stale read, no out-of-range), that the
   ABI header, the Rust side and the C# side agree, and that any ABI layout or version rule in `docs/lanes/RULES.md`
   is followed. `tools/native.sh clippy` and tests.
3. **Never confirm a wrong amount.** Every path that can send Confirm (key, pad, mouse Pay button, mouse on a digit,
   Max then Pay, Back then reopen, ×2/×3 game speed, a second Confirm while the first is in flight) sends it only
   when the game holds exactly the amount shown and it is above 0. Cancel/Back still reaches the game as the game's
   own back. Holding Confirm at 0 must not trap the player: say what happens.
4. **The class.** Bribe (0x15) shares the panel: check it at least in tests or by a developer save you make with the
   dev tools (say how). The field number entry: the report says keys and pad work there and mouse is a follow-up;
   confirm the field entry is not made worse.
5. **Input leaks.** No key or click meant for the panel reaches the game's own menu underneath, and the panel leaves
   no input guard behind when the battle ends, the window closes or the player flees.
6. **Pictures, your own, developer saves only** (devsave 109 as the report did): Pay at 1, a mid amount and Max in
   both looks; look at them. The report notes a one-frame "How much?" overlapping the panel title as the entry
   reopens: fix it if small, else list it.
7. **Tests.** The new tests must fail on ffxu-dev's code (revert the runtime files in a scratch commit, run, restore).
8. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/native.sh clippy`, `tools/native.sh test` (battle), `tools/native.sh build linux` + `install-unity linux`.
- `tools/unity.sh check`; `tools/unity.sh test EditMode "GilEntry|BattleMenu|MessageView|NumberEntry|Bribe|Battle"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/yojimbo-pay-review` (`--selftest-gil`), developer saves only.
- If you change product code: `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/yojimbo-pay-review tools/xleft.sh --host x-left
  sweep 7 15 27` exact.

## Finish

Write `.scratch/yojimbo-pay/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`), line 2
`reviewed head <sha>`, then findings, fixes with commits, checks and follow-ups. Commit it last (`git add -f` for
REVIEW.md only, then commit it), then stop. Clean your run folders on both boxes.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Read-only: `upstream/`, ffx-rust, ff33, the game folder. Never open `~/.config/unity3d/` or any owner save; never
  load or copy an owner report's saves.
- Long jobs run in the background; wait on their exact PID and keep working. Don't end your turn while jobs run.
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded. No subagents.
- Players only via `tools/xleft.sh`; `--exclusive` (windowed runs only) at most 300 s.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
