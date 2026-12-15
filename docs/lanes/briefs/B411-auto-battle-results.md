# B411 auto-battle-results: skip through the battle results while auto battle is on (a setting, default on)

Owner reports, build 197, Remastered, ×2. Read only their text, screenshots and `snapshot.txt`; never load or copy a
report's saves (none were copied):

1. `.scratch/owner-2026-12-15e/reports/2026-12-15_2142_mtgz01/` (results screen after a battle, auto battle on): "when
   autobattle is on, we should skip through the battle results automatically."
2. `.scratch/owner-2026-12-15e/reports/2026-12-15_2143_mtgz01_a/`: "well wrt skipping battle results automatically when
   autobattle is on, make that a setting (default on)."

## What is known

- Auto battle is a booster (`s.Boosters.AutoBattle`; `BoosterView.cs`, `PauseView.cs:1127`). Results: game screen with
  FFXU views `UI/Battle/BattleModel.cs` (`ResultsModel`), `BattleEndView.cs`, `ResultsBackdropCapture.cs`, B360
  results-gear, B386 gear-exchange (the "gear held" exchange runs inside results).
- The game advances results on confirm presses. FFXU already taps the game's buttons in self-tests and B98 msg-skip /
  B344 cutscene-skip-fast; reuse the same input seam (no new native write unless needed).

## Do

1. Settings › Game: a row "Skip battle results in auto battle" (default on), with a description line (B406 style).
2. While auto battle is on and the row is on, the results screen advances by itself: the AP/gil count and the item and
   level-up pages pass at once (or at a short readable beat, say which), and nothing the player must answer is skipped
   (equipment-full / gear exchange choice, Overdrive mode learnt, a key item) unless the game itself auto-picks.
3. Off, or auto battle off: unchanged. No skip in the middle of a story battle's scripted results.
4. Tests that fail first (rule: when to tap, when not), 0 B/frame.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "BattleEnd|Results|Booster|PcSettings|OptionsPanel|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live: a developer save with auto battle on, 3 battles in a row, on then off; a battle with an item drop and one with
  a level-up; `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/auto-battle-results`. Developer saves only.

## Lead note (2026-12-16 00:5x)

B402 battle-ui-polish landed `EmptyResultsSkip` (skips fully empty results by tapping through the game's own waits,
states 0x13/0x1a). Reuse its step/tap seam for the auto-battle skip; don't add a second tapper. B402's review also
notes a steal of an item already held at 99 isn't counted as a gain; keep that in mind if the rule is shared.
