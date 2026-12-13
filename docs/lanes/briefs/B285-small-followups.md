# B285 small-followups: three small leftovers from B277, B281 and B282's neighbours

Three small, independent follow-ups from today's reviews. Do each as its own commit.

1. **Party picker HP bar uses B94's colours** (B277 party-bars review, `.scratch/landed/party-bars/REVIEW.md`).
   `UI/PartyPicker/PartyPickerView.cs` (around the `picker-hp-low` / `picker-hp-ko` classes) flags only HP at or under
   25% and KO. Everywhere else (battle HUD, Triangle party table) HP is orange under 50%, red-orange at 25% or less,
   KO wins: one rule in `BattleHudView` (`LowHpThreshold`, the `HpState` helper; lane B94). Make the picker call that
   same helper (no copied thresholds) and add the orange class and its style in both looks. Test the boundaries
   (0, 24%, 25%, 49%, 50%, full, KO) through the picker's own path; each fails without the change.
2. **AP share row greys under its command line like Sensor's** (B281 always-sensor review, follow-up 1).
   `UI/OptionsPanel.cs`: the Sensor row adds `pc-binding-fixed` when `--always-sensor` overrides it; AP share under
   `--ap-share` does not. Fix the class: make the `Choice(... commandLine: true)` path add the class for every row that
   passes `commandLine`, and drop the per-row add, so no row can forget it. Test: every command-line-locked row on the
   Game page carries the class (fails without the change).
3. **`Interop/README.md` symbol count** (B281 review, follow-up 3): line ~131 says 230 `ffxu_*` symbols. Replace the
   hard number with how to count (`nm -D` on the built library, filtered to `ffxu_`) or keep it current from the
   built library, whichever the file's other sections do.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "PartyPicker|HpColour|BattleHud|OptionsPanel|ApShare|Sensor"`.
- One picture of the party picker with a member under 50% and one under 25% (developer save), both looks; one of
  Settings › Game launched with `--ap-share=on`. Look at them yourself.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/small-followups tools/xleft.sh sweep 7 15 27` stays exact.

## Report

`.scratch/small-followups/REPORT.md`: line 1 `ready <sha>` or `blocked <sha>`; each item's change, test (failing
without it), pictures, sweep; an owner-check text. Commit it with `git add -f` last, and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Players only through `tools/xleft.sh` with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/small-followups`; developer
  saves only (never `~/.config/unity3d/` or `.scratch/owner-*`); `--exclusive` at most 300 s, windowed; never touch
  windows on this machine's desktop; player built from your head (`xleft.sh sync`); clean both boxes after
  (`--host x-left clean --all`, then `--host x-boss`).
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started. Long jobs in the background; never end your
  turn to wait.
- Nothing derived from the game in git. `upstream/`, ffx-rust and the game folder are read-only. No GPL/LGPL.
- Before each commit restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, `python3 -I tools/check-privacy.py`, commit with no attribution.
- If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
