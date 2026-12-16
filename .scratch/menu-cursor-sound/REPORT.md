ready d8bd4236f

# B476 menu-cursor-sound: report

**Rule.** A walk's first direction tap keeps the game's cursor sound; the rest are fed quiet and a native hook
skips the SE for 3 updates.

## Count, live
x-left, developer save 55, O'aka XXIII's weapon shop, Sell list, 3 favourites on top; the same 16 presses before
(020f69003) and after (d8bd4236f): `before-count.log`, `after-count.log`.

Press | Taps | Before: sounds | After: played (dropped)
---|---|---|---
down 7, 6, 12 rows | 7, 6, 12 | 7, 11, 16 | 1, 1, 1 (6, 10, 15)
2 rows (2 presses), 1 row (8) | 2, 1 | 2, 1 | 1, 1 (1, 0)
game order, no walk (3 presses) | 0 | 1 | 1 (0)

16 moves, 37 taps fed in both. Before `FAIL`: 49 cursor sounds (0 dropped), 5 presses off. After `PASS`:
16 cursor sounds (33 dropped), 0 presses off.

## Census (`Assets/FFXU/Runtime/`)
Fixed:
- `UI/Shop/ShopDriver.cs`: shop pages, the reordered Sell list (the report's menu)
- `UI/MenuList.cs`: page rows, choices, battle commands, save and load
- `UI/FieldMenu/` drivers and pages: gear lists, grids, tabs, gear exchange, customize, aeons
- `UI/PartyPicker/`, `UI/Formation/`, `UI/Arena/`: member lists, area grid
- `UI/BattleMenuView.cs` reserve list, `UI/Battle/AimWalk.cs` target aim, `UI/Battle/GilPanel.cs` gil
- `UI/SphereGrid/SphereGridDriver.cs`: nodes
- `UI/BattleEndView.cs`: results gear exchange, a clicked held row (found late)

Not needed, one tap per player move: `StatusDriver`; `BattleMenuView` (5 other sites); `PauseView`, `SaveController`,
`SensorView`, `CloisterView`, `FieldMenuView`, `IntroSkipHint`, `OpeningView`, `SphereGridView`; `GameHost`;
`ClickToMoveController`; self-tests, `Debug/`.

## Tests that failed first
- `unity-test-red3`: 12 of 19 on 1fdabf48d's seams (nine driver walk tests, `MenuList`, `AimWalk`, `GameInput`).
- `unity-test-red4`: 3 of 22 on 9301ac38c (the results-exchange walk, the idle tap).
- Green: `unity-test-green2` 19/19; `unity-test-green3` 22/22.

## Checks
- `tools/unity.sh check`: `FFXU compile ok`
- EditMode, the brief's filter plus `CursorSound|OneCursorSoundPerWalk|Abilities|Items|Overdrive|Arena|Formation|BattleMenu|AimWalk|Gil|SphereGrid|GameInput|BattleEnd`: `TEST EXIT 0`, `total="593" passed="593" failed="0"`
- `tools/native.sh test linux`: `NATIVE TEST OK`; `clippy`: `CLIPPY OK`
- `tools/unity.sh build linux64`: `FFXU build linux64: Succeeded (0 errors)`

## Not verified
- Counters only: nothing was listened to, no picture judged (GLM).
- Results exchange, sphere grid, gil panel, reserve list: EditMode only, no live run.
- L1/R1 member switches keep the game's sound; their SE was not checked.
- No allocation measurement of the `GameInput.Poll` change.
- Lua has nothing to hold here (input and sound plumbing).

Left: `.scratch/menu-cursor-sound/` (evidence, logs, scripts) and three player logs in `.scratch/xleft/`; the x-left
run folder is removed.
