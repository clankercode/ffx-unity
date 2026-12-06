# Lane B96 `minimap-kilika`: the room map shows the whole room (Kilika's docks, boats, buildings), the map number, and a blurred backdrop

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; note "Lua first where it fits");
- the minimap and room map (lane B12): `Runtime/Map/README.md` first, then `MapView.cs`, `MapRenderer.cs` (which room
  parts are drawn, `Opened` / head-height cut, two-sided parts, blended layers, the drawn-whole rule),
  `MapCamera.cs`, `MapData.cs`, `MapMarkers.cs`, `WalkGeometry.cs`, `MapSelfTest.cs`;
- the menu blur (lane B30 `menu-blur`, `Runtime/Look/MaskedBlur/`, `PcMenuBackdrop`, `FieldMenuBackdrop`): how the
  Esc menu blurs what is behind it.

Write in English. One commit per step (or more).

## What the owner asked (2026-12-06)

1. **Missing geometry.** "'Kilika - Ruined Square' shows mostly no geometry, unlike the minimaps in besaid which
   were great. State says Map53 btw. Map 43 (kilika dock) is a little better but still missing most of the
   geometry. It should show the docks, boat, buildings, etc." The owner's picture of map 43's room map is at
   `/data/projects/ffx-unity/.scratch/owner-2026-12-06/kilika-71-72/owner-map43-roommap.png`: the walk mesh glows,
   but only a few huts and the boat's outline are drawn; the wooden docks, the walkways on stilts, the boats and most
   buildings are missing.
   - Find why, with evidence, per part: Kilika's rooms are built differently from Besaid's (stilts and walkways over
     water; big two-sided parts; parts drawn as blended layers or with alpha cut; parts beyond a size or distance
     limit; the head-height cut removing roofs and whole buildings; parts that are map objects (`m_DObjKind`) rather
     than room parts; parts the map's shader treats as sky or water). List the parts of maps 43 and 53 and what the
     map did with each.
   - Fix the rules so the room map and minimap show the room's real structures: floors, docks, walkways, boats,
     buildings (roofs cut only where they hide the player), and keep Besaid's maps as good as they are (before and
     after pictures of two Besaid rooms).
2. **The room number.** "The minimap could show the room number to help with debugging": show the map number (and
   the level path, e.g. `Map 53 · ptkl03`) on the room map, small, beside the place name. Developer only? The owner
   asked for debugging, so show it when the F12 developer tools are available, and add a Settings › Interface row
   ("Show room number") defaulting to off for players if it fits.
3. **Blur behind the room map.** "when the minimap opens, we should blur the bg like when opening the menu": the
   room map's backdrop blurs the scene behind it the way the Esc menu does (the same pass and strength), growing
   in with the panel's opening animation and gone when it closes; the minimap circle itself stays unblurred.

## Lua (RULES)

If lane B91 `lua-api-2` has landed `ffxu.state` with the room id and name, nothing more is needed; otherwise expose
the room id, map number and place name to Lua (`ffxu.state.room`) so a mod could show them, or say why not.

## Saves

The owner's saves 71/72 (Kilika) are at `/data/projects/ffx-unity/.scratch/owner-2026-12-06/kilika-71-72/`
(read-only; copy into your own run folder for `--loadpack=`, never write or commit them, delete your copies when
done). Map 53 (Ruined Square) is a short walk from the dock, or use the F12 Room Graph warp. Developer saves for
Besaid.

## Checks

- EditMode tests for the part rules you change (a stilted walkway kept, a roof over the player cut, a sky part never
  drawn), and for the room number text.
- Pictures (room map and minimap) of Kilika maps 43 and 53 and two Besaid rooms, before and after, both looks.
- The map's cost when open and closed (main thread, render thread, GPU; mean and p95/p99), with the blur on.
- `tools/unity.sh check`, `tools/unity.sh test`. The 3-save sweep only if you touch shared code outside `Runtime/Map/`
  (the blur may: say).

## When done

Write `.scratch/minimap-kilika/REPORT.md` in the worktree, first line `ready <sha>`: the cause per missing part, the
fixes, the pictures (paths), the cost, the EditMode totals. Commit it with `git add -f` as the last commit, and stop.
A review follows (RULES).
