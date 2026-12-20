verdict: land with follow-ups

Reviewer: independent, read-only. Diff `cb4393416..HEAD` (HEAD = e16ebf442) over unity/ tools/ docs/. No builds or runs.
Nothing blocks landing. No crash, leak, thread misuse, index overflow or Classic-look change was found. Findings 1 and
2 put plants in the wrong place, and finding 3 is an all-rooms behaviour change with no census. If a fix round is
cheap, do 1 and 3 before landing; the rest can follow.

Checked and fine (no finding):
- Worker/main split. CollectDonors and ComputeData use only managed maths (Quaternion.Euler is thread-safe). Meshes
  and materials are made in ApplyData on the main thread.
- Leaks. ApplyData calls Clear() first. Clear runs from DropRoom (so on every room change, visibility rebuild, F7
  rebuild and quality change) and Dispose runs from OnDestroy. Meshes are HideAndDontSave and freed with
  CoreUtils.Destroy. The materials are references to CreatedPlantMats, which `_materials` owns and frees.
- Cancelled setups. QueueDraws skips destroyed materials (Unity null), and DropRoom clears `_moonflow`.
- Battle park. Apply(false) means `_on` is false, so nothing is queued.
- Classic look. Quality is Off, so FoliageBuilt is false and no donors are made. The still-water code is only in
  FoliageRules.Weights, which runs only for Remastered plant copies.
- Index format. One draw switches to UInt32 above 65535 vertices, and the room total is capped at 200k.
- Bank draping. Emit/CopyGround/DonorBed use the same corner order: k&1 -> X/u, k&2 -> Z/v in the donor's unturned
  frame. The corners are turned and scaled consistently, and heights are re-based per vertex as
  `copy + (y - own) * scale`. The step and slope refusal and the foot-bump check read correctly. Tests cover the
  slope and the step.
- Determinism within one process. Dictionary order is insertion order, groups are sorted, and the RNG is seeded.
- IL2CPP. No reflection, no dynamic code, and only C# 9 patterns and tuples.
- e16ebf442 (hero table read only for Macalania) is correct. HeroPlacements stays empty and HeroMeshTexts stays null
  for other sets, which is what line 1444 already guards. See finding 9 for one note.

---

1. should-fix: shore plants just above the water become "water" donors and are copied onto open water, floating in
   the air.
   FloraMoonflow.cs:72 (ClassifyIsland), with FoliageRules.cs IsStillWaterPlant (`footY <= wl + StillWaterBand`,
   band = 15 units = 1.5 m), and FloraMoonflow.cs:277 (`foot.y = donor.Foot.y`).
   Scenario: WaterArea is the bounding rectangle of all level water meshes (FoliageRuntime.cs ~2219-2230), and FFX
   water meshes run under the banks. A grass tuft on the shore inside that rectangle, with its foot at wl+5 (0.5 m
   above the water), passes IsStillWaterPlant. ClassifyIsland checks the water rule before the bank rule, so the tuft
   becomes Role.Water. Shore tufts repeat, so Families keeps them. ComputeData then puts copies at points where
   OnWater is true (open water, no ground) with `foot.y = donor.Foot.y`, so each copy floats 0.5-1.5 m above open
   water. The bank rule at line 75 refuses these islands as bank donors, so they cannot be placed as bank copies
   either. The test case `StillWaterPlantsAreThoseAtTheSurface(-1.0, 0.5, true)` (foot 1.2 m above the water counts
   as "in" it) builds this in.
   Fix: accept a water donor only where the donor itself is on water, using the same test as the copies. In
   ComputeData, or in ComputeMoonflow before ComputeData, drop Role.Water donors whose `site.OnWater(d.Foot)` is
   false; tufts on the bank then fall through to the bank rule. Better still, place water copies relative to the
   water there rather than at the donor's absolute y: get `wy` from TryWaterAbove for both the donor and the copy,
   then set `foot.y = wy_copy + (donor.Foot.y - wy_donor)`.

2. should-fix: a water copy's footprint is never checked, only its centre, and water donors have no width cap.
   FloraMoonflow.cs:66-77 (MaxBankWidth applies only to bank donors) and FloraMoonflow.cs:278-283 (only the centre's
   OnWater and FromWalk are tested).
   Scenario: a repeated wide floating card (a reed bed, a foam or leaf strip up to 48 triangles, any width) is
   copied 8 units from the walk, measured from its centre. Its far edge can lie over the walked floor, a jetty or
   the bank: lily cards end up through the bank or under the player's feet. Bank copies already avoid this through
   CopyGround's corner checks (MinCornerFromWalk, ground at every corner).
   Fix: give water donors a width cap (similar to MaxBankWidth), and test the four turned footprint corners with
   OnWater and `FromWalk >= MinCornerFromWalk`, as CopyGround does for bank copies.

3. should-fix (fix the class): the still-water profile changes every room that has level water, the sea included,
   and there is no census for it.
   FoliageRules.cs (Weights, `still` block, and IsStillWaterPlant).
   Scenario: every room with a "FFXU/Classic/Water" level surface takes the profile: Besaid beach, Kilika port, Luca
   docks, Baaj, Mi'ihen coast. The profile multiplies amplitude by .35, and that amplitude scales the current's sway
   as well as the wind's. A SeaPlant in 1-4.5 m of sea water whose top comes within 1.5 m of the surface
   (`footY >= wl - 45 && topY >= wl - 15`) loses 65% of its current sway in rooms where the water is not still. Shore
   grass up to 1.5 m above the water inside the water rectangle also turns stiff and calm (the same rule as finding
   1). The brief asked to "check whether the same rule should apply". The lane's census covers only genk*: there is
   no list of which other rooms and islands changed, and no picture outside the Moonflow. RULES ("fix the class")
   asks for an all-rooms census.
   Fix: (a) add an all-rooms census line, for example in the Weights caller or the foliage room log: islands and
   triangles that took the still-water profile, per room. Run it over the usual sweep and look at the sea rooms.
   (b) Probably leave SeaPlant kind out, or require `topY >= wl` (the plant reaches the surface), so that plants
   below the surface keep the current. (c) Require `footY <= wl + small` (about 2-3 units) rather than 15, so shore
   plants are not counted.

4. follow-up: standing water donors (reeds, blossoms) are copied at their donor's absolute foot depth, whatever the
   water depth at the copy's spot.
   FloraMoonflow.cs:277.
   Scenario: a reed rooted 4 m down (IsStillWaterPlant allows a foot down to wl-45) is copied over 1 m-deep water,
   so its stem goes through the bed. A reed rooted in the shallows is copied over deep water, so its foot hangs in
   open water, which you can see from underwater or through the water's transparency.
   Fix: for upright water donors (height above about 3 units), find the bed under the copy (a FloraGroundSupport or
   seabed lookup with no water clamp). Then refuse the copy, or shift it, when the bed's depth differs from the
   donor's by more than a few units.

5. follow-up: OnWater ignores ground between the water level and level+1.5.
   FoliageRuntime.cs:1151 (`TryFindGround(new Vector3(x, level + MinAboveWater, z), null, default, out _, 0f, 30f)`
   searches only from level+1.5 upward).
   Scenario: a muddy shore or sandbar at level+0.5 has the water mesh running under it. OnWater says "open water",
   and a lily copy at donor.Foot.y (about level-1) is placed under the bank's surface, where it is hidden or
   z-fights.
   Fix: start the search at `level - 2` (maxDrop 2 at level+1.5 would do), or require
   `wy > groundY + small` (the water's surface above any ground there).

6. follow-up: copies drawn through FloraDrawPass ignore the user's foliage distance and fade.
   FloraMoonflow.cs:533-545.
   Every other generated layer has a MaxDistance from FoliageDistances, scaled by `foliage-distance-scale`. The
   Moonflow copies are always drawn as one world mesh per material. This is cheap at today's counts (1-6k
   triangles), but the Low setting and the distance slider do not reach them. Their culling bounds cover most of
   the room, so per-material frustum culling almost never culls.
   Fix: none needed now. If the cap is ever raised, split the groups into spatial cells and apply
   FoliageDistances.RegionSet.

7. follow-up: Moonflow ApplyData shares asset step 8 and its "Assets:crystal" timing tag.
   FoliageRuntime.cs:3747-3754.
   Main-thread mesh building (SetVertices/SetUVs/UploadMeshData for up to 200k vertices at the cap) runs in the same
   budgeted step as the crystal and hero pieces, and its time is reported under "Assets:crystal". Today's sizes are
   small, but a cost regression would be hidden and could not be split across frames.
   Fix: set `setup.LastAssetTag = "Assets:moonflow"` around it, or give it its own step (AssetStepCount + 1).

8. follow-up: the room seed uses `StringComparer.Ordinal.GetHashCode(setup.Room)`.
   FoliageRuntime.cs:1155.
   .NET does not promise string hash codes are stable across runtimes or versions. Mono and IL2CPP are probably
   stable today, but a runtime change would quietly change every Moonflow layout, and with it gallery and pixel
   comparisons.
   Fix: use a fixed FNV-1a hash over the room's characters, or FloraRng.Hash over the characters.

9. nit (e16ebf442): `FloraHeroes.SetHasHeroes` is a fixed Macalania-only list.
   FloraHeroes.cs:233-235, FoliageRuntime.cs:2098.
   (a) In a dev build, `--hero-dir=DIR` with a placements.txt line for another region's room (for example
   authoring a Moonflow hero piece) is now ignored with no message. (b) `_table` is cached once per process, so the
   13-52 ms was a cost on the first room, not on every room as the coordinator's note says; the FloraHeroes.cs
   comment ("on the first Moonflow room") is the accurate one. (c) `OnlyMacalaniaReadsTheHeroTable` tests only the
   predicate, not that RoomSetup uses it.
   Fix: allow `BuildFlavor.IsDev && GameSettings.Arg("hero-dir") != null` through as well, or log once when
   hero-dir is set in a set without heroes. The test is fine as a guard on the table.

10. nit (tests): a few tests are weaker than their names.
    - `TheSameRoomGrowsTheSameCopies` compares two runs in one process. It cannot catch finding 8.
    - `CopiesKeepTheirDonorsSwayKindAndTakeTheirOwnSeed` uses a fixed 2.82 weight. It shows `w.w` is passed through
      unchanged, not that the still-water profile reaches the copies; that would need Weights then CollectDonors
      then ComputeData.
    - No test covers finding 1: a tuft at wl+5 inside the water rectangle should not be a water donor, or should
      not be copied onto open water.
    - No test covers finding 2: a water copy's footprint corners staying off the walk.
    Add tests for findings 1 and 2 with their fixes.

Counts: blocker 0, should-fix 3, follow-up 5, nit 2.
