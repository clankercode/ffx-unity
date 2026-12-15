# Review and fix B386 gear-exchange (agy Gemini 4 Neon, high)

You own the independent review of lane B386 in `/data/projects/ffx-unity-wt/gear-exchange` (branch
`lane/gear-exchange`). The implementer reported `ready af908bd65` (head d1614c9bb); its report is
`.scratch/gear-exchange/REPORT.md`; the brief is `docs/lanes/briefs/B386-gear-exchange.md`. The diff is
`git diff ffxu-dev...HEAD` (native `ffxu_battle_end_held_gear`, `BattleEndView`, the battle-results USS,
`SpoilsModelStage`, `ReserveGearStage`, `LoadingView`, `GearDetailPanel`, the self-test, tests).

The lane's changes: (1) the held-gear column in the battle-results gear exchange shows only whole rows, with
"↑/↓ N more" never over a row, at every aspect and UI scale; (2) no hover-select on the held and won lists, the wheel
steps one row per notch, a scrollbar; (3) held rows show slots, sell price and owner like won rows, and an inline
details panel in both columns; (4) `SkinMirrorCull` wired into the spoils tray, reserve stage and loading view.

## Do

1. Merge `ffxu-dev` into the lane if it is behind, and commit the merge.
2. **Game truth.** The new native export reads `END_GEAR_LIST`: check the record layout, the count bound (200), and
   that a stale or empty list after the screen closes can't be read. Every exchange action still goes through the
   game's own inputs; a cancelled or refused exchange leaves the game's gear unchanged. Sell prices match
   `arms_rate.bin` and the shop. Compare with ffx-rust (read-only, `upstream/`).
3. **Mouse, wheel, keys, pad.** No double inputs (rapid wheel, click + key on one frame, scrollbar drag + wheel), the
   game cursor and the drawn cursor always agree, L2/R2 jumps, focus/hover in both looks.
4. **Layout.** Whole rows only at 16:9, 21:9, 4:3 and short windows, UI scale 1-2; the compact `.br-short` path and
   the floating-card fallback on very short windows; nothing else on the results screen moved (spoils, AP, items).
5. **Mirror cull.** The three new `SkinMirrorCull` users: revision resync, disposal, no leaks over 20 battles.
6. **Cost.** Per-frame allocations and main-thread time on the exchange screen with 154 held items while scrolling
   and hovering: none per frame in steady state.
7. **Pictures.** Look at the lane's shots and take your own of the exchange screen in both looks at 16:9 and 21:9,
   scrolled and hovered; say what each shows.
8. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/native.sh test` and `tools/native.sh clippy` if you touch native; `tools/unity.sh check`;
  `tools/unity.sh test EditMode "BattleEnd|Spoils|GearCompare|Results|Mirror|Reserve"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/gear-exchange-review`, developer saves only
  (`--selftest-gear-exchange --devsave=79 --battle=17,0,1`).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/gear-exchange-review tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Finish

Write `.scratch/gear-exchange/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`),
line 2 `reviewed head <sha>`, then findings, fixes with commits, checks and follow-ups. Commit it last (`git add -f`
for REVIEW.md only, then commit it), then stop. Clean your run folders on both boxes.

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
