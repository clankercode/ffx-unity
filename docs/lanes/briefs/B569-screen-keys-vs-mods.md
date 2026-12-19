# B569 screen-keys-vs-mods: [T] Grid Stats does nothing when a mod took T

Owner report, build 246 (`fa883355`), Remastered, Sphere Grid open in Cavern of the Stolen Fayth. Read only its text,
screenshot, `map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-20a/reports/2026-12-18_1403_nagi05/`: "[T] key doesn't work for grid stats". The screenshot
   shows the panel titled "Grid Stats [T]" and the toolbar button "Stats [T]".

## What is known

- `Runtime/UI/SphereGridView.cs` ~line 1239: T toggles the stats panel only when `StatsKeyFree()` (line ~3193:
  `FfxuKeys.ModConflict(..., Key.T) == null && ModKeys.Holder(Key.T) == null`). G (Auto-fill) works the same way.
- Smarter Autobattle (`StreamingAssets/mods/smart-autobattle/main.lua` ~line 821) binds its pause key from the choices
  `{ "P", "T", "G" }` (fix a0799afa2). FFXU's free camera holds P (B497), so the mod takes **T**, and the Sphere Grid
  then gives T up. If T were taken too, it would take G and Auto-fill would lose its key the same way.
- The labels do not follow: the panel title and the toolbar still say "[T]" (line ~3377 and the toolbar text) while the
  key is refused; the Auto-fill button already drops "[G]" when G is not free (line ~2218).
- `FfxuKeys.ModConflict` (`Runtime/FfxuKeys.cs` ~254) refuses a mod's key held by FFXU's actions in any mode, the game,
  or reserved keys, but FFXU's screen-local keys (Sphere Grid T and G, and any other screen's own letter keys) are not
  in that table, so a mod can take them.

## Do

Fix the class, not the instance:
1. Find every FFXU screen-local key (grep `wasPressedThisFrame` in `Runtime/UI/` and the other views: Sphere Grid, menus,
   map, editors). Put them where `ModConflict` sees them, so a mod's bind never takes a key an FFXU screen uses, and
   the refusal is logged as today.
2. Give Smarter Autobattle (and any other mod with a fallback list) choices that are free after that, and check its
   panel hints still name the key it got.
3. Every on-screen hint that names a screen key shows it only when the key works (the T title/button like the G one).
4. Tests that fail first: a mod bind of T/G is refused; the stats key works with Smarter Autobattle loaded; the label
   rule.

## Checks

`tools/unity.sh check`; `tools/check-test-filter.py` then `tools/unity.sh test EditMode "SphereGrid|ModKeys|FfxuKeys|Modding|SmartAutobattle"`
(adjust to what you touch). One live check on x-left (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/screen-keys-vs-mods`,
developer saves only) with the owner's mod set on: open the Sphere Grid, press T, stats panel toggles; the Smarter
Autobattle panel names its pause key and that key works in battle.

## Not this lane

The walking-model arm, hands and tail (B568).
