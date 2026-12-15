# B387 close-buttons-doom-chip: Doom count on the battle chips; close/Save/Cancel buttons on Scan and bug report

Two owner reports, build 186, Sin battles (map 204 `sins04_a`), Remastered. Read only their text and screenshots;
never load or copy a report's saves:

1. `.scratch/owner-2026-12-15b/reports/2026-12-15_1204_sins04_a/`: "in the player list and target box above battle command input (all in bottom left
   of screenshot), the 'Doom' chip should include the counter, so it can show 'Doom (6)' or similar."
2. `.scratch/owner-2026-12-15b/reports/2026-12-15_1444_sins04_a/`: "the scan window should have a close button (maybe X in top right). also the bug
   report window should also have save and cancel buttons."

## What is known

- Status chips: `Runtime/UI/Battle/BattleStatuses.cs` (`BitDoom = 39`); B375 overhead-badges (92cc90f4d) already
  reads the Doom count and formats it without allocating (`FormatDoomBadge`, "DOOM N"). The party list and target box
  chips (B84 battle-hud, B85) show "Doom" without it.
- Scan window: `Runtime/UI/Battle/SensorView.cs` (`ScanPanel`; B48 sensor). Bug report window:
  `Runtime/Debug/BugReports.cs` (help line "[Ctrl+Enter] Save report [Esc] Cancel", ~l.888; B111/B129/B140).

## Do

1. Doom chips in the party list and target box read "Doom (N)" (the count B375 reads; Classic in the game's own
   style), every place a status chip shows Doom; no allocation per frame.
2. Scan window: an X close button top right (mouse; same action as the key that closes it today).
3. Bug report window: Save and Cancel buttons beside the help line doing exactly what Ctrl+Enter / Esc do; the
   focus rules (B135: hidden field takes no focus) stay.
4. Tests that fail first (chip text with a count, both buttons wired to the existing actions).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "BattleStatus|BattleHud|Sensor|BugReport|Badge"`.
- Small lane, no pictures needed; say in REPORT.md what each test proves.

## Not this lane

- Overhead badges (B375); other status chip layouts.
