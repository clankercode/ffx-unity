# B552 remiem-door-emblems: the Magus Sisters' emblems sink into Remiem's temple door

Owner report, build 176, Remastered, camera Game, ×1. Read only its text and `snapshot.txt`; never load or copy the
report's saves.

1. `.scratch/owner-2026-12-14-e/reports/2026-12-14_1752_lmyt00/` (Remiem Temple, `lmyt00`, a cutscene/event):
   "the magus sister's emblems on the door to Remiem temple aren't fully visible, like they clip into the door a
   bit."

The report was never given a lane (task #303).

## What is known

- The emblems are probably separate pieces (decals or thin meshes) set just in front of the door, or carved into its
  texture. In Classic they show fully (check this first: if Classic also clips, it's the game's own and the lane
  closes with a Classic/Remastered pair).
- Remastered things that move or push surfaces and could swallow a thin piece in front of a door:
  - relief / parallax on the door (B113 relief-strength, `FloraPathDetail.cs`, `PathRelief.cs`) pushing the
    door's apparent surface out past the emblem;
  - the decal and depth-offset work in B503 decal-flicker (z-fight fix that may have pushed the emblem back);
  - SSAO, fog, or the room-shadows pass darkening the emblem so it reads as sunk;
  - B149 room-shadows / B165 shadows-outlines.
- Other doors with emblems or plaques in front of them (Besaid, Kilika, Djose, Macalania, Bevelle temple doors and
  cloister plates) likely share the cause.

## Do

1. Reproduce on a developer save at Remiem (lmyt00) in both looks at the game camera; if no developer save reaches
   it, use `--map` / room warp to lmyt00. Stills: Classic, Remastered, and Remastered with each suspect pass off.
2. Find the pass that hides the emblems; fix it for the whole class (thin pieces set close in front of a surface),
   not by a Remiem exception. Census: the other temple doors and emblem/plaque surfaces above, before/after.
3. Tests that fail first for the rule you change (e.g. a depth-offset or relief rule for co-planar pieces).

## Checks

- `tools/unity.sh check`; filtered EditMode for what you touch (e.g. `Relief|PathDetail|Decal|RoomShadows|Ssao`
  plus the RULES guard words) with `tools/check-test-filter.py`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/remiem-door-emblems`, developer saves only. Sweep `7 15 27`.
  Classic unchanged. Cost flat.

## Pictures

The lead looks at your stills: put the sheets in `.scratch/remiem-door-emblems/` and name them in your REPORT.
Describe in words what each shows; don't rely only on your own reading of them.

## Owner rule

Visual only: no colliders, walk-mesh, camera-collision, map or game-state change.

## When done

`.scratch/remiem-door-emblems/REPORT.md`, first line `ready <sha>` or `blocked <sha>`.
