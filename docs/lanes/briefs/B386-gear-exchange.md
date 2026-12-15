# B386 gear-exchange: a more useful "Gear exchange" screen (battle results, equipment full)

Five owner reports, build 186, Sin · City of Dying Dreams (map 204 `sins04`), Remastered, the battle results'
Gear exchange screen (equipment full). Read only their text and screenshots (and `snapshot.txt`); never load or copy
a report's saves:

1. `.scratch/owner-2026-12-15b/reports/2026-12-15_1208_sins04/`: "the equipment held list here shows the last list entry as half off the list. we
   probably need the UI component to be a bit taller".
2. `.scratch/owner-2026-12-15b/reports/2026-12-15_1209_sins04/`: "when I hover over equipment held on this screen, it should show me info about that
   bit of equipment. Similarly, on the RHS we should see all details for the current weapon we're either tossing stuff
   for or not. Basically we want this to be a bit more useful of a screen."
3. `.scratch/owner-2026-12-15b/reports/2026-12-15_1210_sins04/`: "scrolling on the list on the left can cause it to flicker rapidly between two
   options".
4. `.scratch/owner-2026-12-15b/reports/2026-12-15_1211_sins04/`: "in the equipment list on the left, we should show the hollow/full circles, gil
   price, and character; just like we do on the right".
5. `.scratch/owner-2026-12-15b/reports/2026-12-15_1207_sins04/`: "soft armband here in the gear list has faces drawn backwards (like the geom is a bit
   seethrough / bw rendering order). Most gear is fine, but occasionally one of them is not."

## What is known

- The screen is `Runtime/UI/BattleEndView.cs` (B28/B50 results, B80 gear-compare, B107 drops-3d tray
  `SpoilsModelStage`, B121 spoils-classic, B360 results-gear sell prices). "Equipment held" is `_heldColumn` with
  "↑ N more / ↓ N more" labels (~l.830); in the screenshot the last row is cut by the column's bottom edge and the
  "↓ 162 more" label sits over a row.
- Report 5: B372 mirrored-models (landed 19bcd4f63, first in build 189) flips `_Cull` per submesh for mirrored skinned
  draws via `SkinMirrorCull`; its follow-up (b) says `SpoilsModelStage`, `ReserveGearStage` and `LoadingView` are
  not wired to it. A gear mesh reusing another piece's mesh mirrored (negative scale) would draw inside out there.
- B80 gear-compare already shows details for a piece; reuse its panel, don't build a second one.

## Do

1. **Fit:** the held list shows only whole rows (height to a whole number of rows, or rows clip cleanly with the
   "more" labels in their own lines, never over a row), at 16:9/21:9/4:3 and UI scale 1-2.
2. **No flicker:** wheel and drag scrolling move one step per notch and never bounce between two rows (find the cause:
   hover re-selecting the row under the pointer as the list scrolls, a scroll clamp fighting a keep-in-view, etc.).
3. **Same row facts on both sides:** held rows show the slot circles (hollow/full), the sell price in gil and the
   character, as the won rows do.
4. **Details:** hovering (or choosing with keys/pad) a held piece shows its details (abilities, slots, who wears it,
   price); the won side shows the full details of the chosen won piece. Both looks.
5. **Inside-out gear:** wire `SpoilsModelStage` and `ReserveGearStage` (and `LoadingView` if it shows models) to the
   B372 mirror rule; census every gear model the tray can show (all weapons/armour) for inside-out faces.
6. Tests that fail first (row fit, one step per notch, the mirror rule on the tray).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "BattleEnd|Spoils|GearCompare|Results|Mirror|Reserve"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/gear-exchange`, developer saves only (make an equipment-full
  devsave with the dev tools if none exists; say how): pictures of the screen in both looks at 16:9 and 21:9 with a
  held piece hovered, a scrolled list, and the armband (or any mirrored gear) in the tray. Look at every picture
  yourself and say what it shows.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/gear-exchange tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Not this lane

- The game menu's own Equip screen; shop screens (B102).
