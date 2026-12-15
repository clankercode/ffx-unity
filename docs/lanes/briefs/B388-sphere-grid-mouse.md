# B388 sphere-grid-mouse: lock spheres, empty-node spheres, mouse-only menus and grouped sweeps

Three owner reports, build 186, Sin · Tower of the Dead (map 327 `sins09`), the sphere grid, Remastered. Read only
their text and screenshots; never load or copy a report's saves:

1. `.scratch/owner-2026-12-15b/reports/2026-12-15_1453_sins09/`: "in the same way we have an 'activate' button for other spheres that we're
   on/adjacent to, it would be nice to have one for lock spheres, too."
2. `.scratch/owner-2026-12-15b/reports/2026-12-15_1454_sins09/`: "when we select an empty adjacent node, we could have a (default collapsed) section
   that allows using HP spheres or Strength spheres or whatever. Also we should have a button somewhere that allows you
   to get to the command/move/use menu using just the mouse (and scrolling in the use menu etc can go up/down by 1 so
   that is usable too)".
3. `.scratch/owner-2026-12-15b/reports/2026-12-15_1510_sins09/`: "for long sweeps, instead of saying like +38 more, the list of nodes we'd activate
   should group by type and aggregate the stats. so it might be like 4x HP (+900), 6x Defense (+15), etc. Also with the
   list of spheres under that (this is all in the box in top left), we should show any spheres for which we have
   insufficient inventory in red ... We should have a setting for whether to halt or not in the case we would skip/miss
   nodes. This can be exposed as a checkbox under the move&sweep button that is easily toggleable by the player."

## What is known

- `Runtime/UI/SphereGridView.cs` ("Activate Now" `_btnActivate`, preview), `Runtime/UI/SphereGrid/`
  (`SphereGridPlanner`, `SphereGridDriver`, `SphereGridCanvas`); B32 sphere-grid, B348 labels, B358 sphere-stock.
  Everything goes through the game's own sphere-grid menu inputs (the driver), never by writing the grid.
- Lock spheres (Lv. 1-4 Key Spheres) and empty-node spheres (HP/Str/... Spheres, Attribute spheres) are the game's
  own "Use" actions; find which inputs the game takes for each.

## Do

1. **Lock spheres:** an Activate button when a lock is adjacent and the right Key Sphere is held (greyed with the
   reason otherwise).
2. **Empty node:** selecting an empty adjacent (or current) node shows a collapsed-by-default section listing the
   usable fill spheres held (counts), each a button that uses it there.
3. **Mouse-only:** a visible button opens the game's command menu (Move/Use/Activate/...) and each entry is clickable;
   wheel steps the Use list by one row.
4. **Sweeps:** the activate preview groups by node type with the summed stat ("4× HP (+900)", "6× Defense (+15)") in
   place of "+N more"; the needed-spheres list shows short ones in red; a checkbox under Move & sweep, "Stop before a
   skipped node", saved in settings, which the sweep obeys.
5. Tests that fail first (grouping/sums, short-stock flag, halt rule, lock-sphere eligibility).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "SphereGrid"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sphere-grid-mouse`, developer saves only: pictures of a lock
  Activate, the empty-node section, the mouse command menu, and a long grouped sweep with a short sphere in red, in
  both looks. Look at every picture yourself and say what it shows.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sphere-grid-mouse tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Not this lane

- Changing the grid's rules or any sphere's effect.
