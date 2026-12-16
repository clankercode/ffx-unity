# B476 menu-cursor-sound: one cursor sound per move the player sees

Owner report, build 214, Remastered. Read only its text, screenshot, `map.png` and `snapshot.txt`; never load or copy
a report's saves.

1. `.scratch/owner-2026-12-16h/reports/2026-12-16_1845_hiku05/` (airship corridor, Weapon & Armour Shop, Sell list,
   favourites pinned on top): "the up/down sound for navigating the list can seemingly play too much on this menu when
   going down the list."

## What is known

- `Runtime/UI/Shop/ShopView.cs` ~684-720: when the Sell list is reordered (favourites first, `ShopModel.IsReordered`),
  FFXU drives the game's own cursor to the target row with `ShopDriver` taps (`StepList`, ~406). One display step can
  be several game rows, and each tap may play the game's cursor sound.
- Likely the same class wherever FFXU walks a game cursor for the player: equipment page, party picker, gear exchange,
  customize, sphere grid, `MenuList` with `AbsoluteCursor`.

## Do

1. Count it first: log the cursor sounds per player press on the reordered Sell list (one press down → how many sounds).
2. Fix the class: a walk FFXU makes on the player's behalf plays at most one cursor sound per player move (mute the
   game's cursor sound for the extra taps, or play our own once). Census every driver that walks a game cursor and
   apply the same rule.
3. Tests that fail first: per driver, a press that needs N taps produces one sound.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Shop|MenuList|Equipment|PartyPicker|GearExchange|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- A live run with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/menu-cursor-sound`, developer saves only: the sound count
  per press, before and after, on a reordered Sell list.
