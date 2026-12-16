# B489 results-chest-flag: tell a chest's gear exchange from a battle's by the game's own flag

B461 follow-up 2 (BACKLOG "B461 ui-polish-5"). The results/gear-exchange screen decides "chest or battle" by a
content rule (party rows, gil or drops). A battle with no party rows, no gil and no drops (an aeon-only fight, or a
boss that gives nothing) still reads as a chest's exchange.

## Do

1. Expose the game's chest flag `g_AtelMenuOtakaraFlag` (0x0132_70f0) in the snapshot: a native field read each
   update next to the other menu fields, carried through the C# snapshot struct (check how B461's other results
   fields travel; keep the snapshot size/version checks in step).
2. Use it in `Runtime/UI/BattleEndView.cs` (the chest-or-battle rule): the flag wins; the content rule stays only
   as the fallback when the flag can't be read.
3. Tests that fail first: an empty battle (no rows, gil, drops) with the flag off is a battle; with the flag on is a
   chest. Native test for the read.
4. If a mod-facing field or API is needed, ask the lead first (CurrentApi is 42).

## Checks

- Native: the project's native test command for `native/ffx-unity-core` (clippy clean).
- `tools/unity.sh check`; `tools/unity.sh test EditMode "BattleEnd|Results|GearExchange|Snapshot|QuitCodes|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live (developer saves only): one chest with a full inventory after a battle, and one ordinary battle; log lines
  showing the flag value and the screen's choice.
