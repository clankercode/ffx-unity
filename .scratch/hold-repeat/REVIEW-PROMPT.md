# Review and fix B359 hold-repeat (agy Gemini 4 Neon, high)

You own the independent review of lane B359 in `/data/projects/ffx-unity-wt/hold-repeat` (branch `lane/hold-repeat`).
The implementer (agy Gemini 4 Neon) reported `ready c389b285f`; its report is `.scratch/hold-repeat/REPORT.md`; the
brief is `docs/lanes/briefs/B359-hold-repeat.md` (owner: holding Up/Down in shop menus is slow, maybe since the recent
double-input fixes). The diff is `git diff ffxu-dev...HEAD` (33 files, about 2570 lines: native `input_timing.rs`
hooks for `Pad_RepeatButton`, `TOMenuGetPadStatus`, `TOGetPadStatus`, `AbmapReadPad`, `InputManager` hold timers,
`TkMenuListWindowCtrl` scroll cut-short; C# `MenuRepeat.cs` shared profile; every FFXU menu migrated; Settings ›
Controls › Menu repeat speed Normal/Fast/Fastest, default Fast; `--menu-repeat=`).

Claimed cause: B333 (`20786ae5e`) moved the game's repeat timers onto real time, which fixed double taps at ×4-×16
but put every native menu back on the game's slow ×1 cadence (400 ms delay, 6 Hz, no acceleration); FFXU's own
menus had no hold-repeat at all (Settings: `wasPressedThisFrame` only). The fix: one shared rule (Fast: 200 ms,
13.3 Hz, ×2 after 0.9 s), real clock only, virtual-clock sweep/replays untouched.

## Do

1. First merge `ffxu-dev` into the lane if it is behind, and commit the merge.
2. Check the cause against B333 and the game's own functions. Is every native hook's replacement faithful in what it
   returns (bits, edge flags, the `ToPadTracker` continuity B333 added, analog stick vs d-pad vs keyboard), and does
   it leave every non-menu caller alone (field walking, battle timing, mini-games, blitzball, name entry's own
   rules, the airship map)? A hook that changes game behaviour outside menus is a blocker.
3. B333's invariant: a single tap is exactly one step at every speed ×1-×16, keyboard, pad, stick, click. Re-prove
   it yourself, including a tap during a held key on another axis and release/re-press inside one poll.
4. The `TkMenuListWindowCtrl` scroll cut-short: does cutting the 10-frame animation ever leave the list drawn at
   the wrong row, skip an item, or desync the game's own cursor index from what is drawn? Check top/bottom wrap
   and lists shorter than the window.
5. Replays and the sweep: is the virtual clock path byte-identical to before (sweep exact, replays unchanged)?
6. Setting: default for new and old settings files, the row's wording and place (look at
   `.scratch/hold-repeat/controls-page.png`), live apply, CLI beating the setting, thread safety of the native
   preset.
7. Cost: per-frame allocations in the shared C# rule (should be 0 B), and the native hooks' cost.
8. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/native.sh clippy`; `tools/native.sh test linux`; `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Input|Menu|Shop|FieldMenu|Options|Repeat|Operations|FfxuKeysTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hold-repeat-review`, developer saves only:
  `--selftest-hold-repeat`, `--selftest-input-speed` (×1/×4/×8/×16), one battle with several enemies (target
  cursor hold), and a short field walk at ×4 to show walking is unchanged.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hold-repeat-review tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Finish

Write `.scratch/hold-repeat/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`), line 2
`reviewed head <sha>`, then findings, fixes with commits, checks, follow-ups and the owner-check line. Commit it last
(`git add -f` for REVIEW.md only), then stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Long jobs run in the background; wait on their exact PID and keep working.
- Players only through `tools/xleft.sh`; developer saves only; never `~/.config/unity3d/`; nothing derived from the
  game in git; clean the boxes after (`--host x-left clean --all`, `--host x-boss clean --all`).
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded. No subagents.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
