ready 32d1e78a9

# B251 hair-gaps

Code is `37ff76dde`, merged with ffxu-dev at `32d1e78a9`. B246 has not landed yet.

## 1 + 2. Kimahri's beard gap and ponytail gap: already fixed by B247 (build ≥144), no new code

**Cause.**
- Kimahri's HD beard and the end tuft of his ponytail are cloth items with red ≤ .3 pin rows.
- Before B247, the low-cloth transfer moved those pinned rows with the matched low cloth.
- So the beard opened a dark slit under the chin, and the end tuft tore off the end of the hair stick.
- B247 garment pins (Hold 1 for red ≤ .3, Hold .5 for their neighbours) keep both on the skin. B247 is in build 144, so the owner's build 143 did not have it.
- `--garment-old` brings back the old rule.

**Proof.** All shots use the owner's saves `0139_kami01` and `0140_kami01`.
- `shots/gold-beard-c004/closeup-c004-02-t330.png` (old rule) shows the slit under the chin.
- `shots/aft-beard-c004/…-t330.png` is full.
- `shots/aft-beard-low-c004/…-t330.png` (normal detail) is full.
- `shots/gold-pony-c004/…-t120.png` shows the tuft torn from the stick.
- `shots/own-pony-c004/…-t120.png` and `shots/aft-pony-c004/…-t120.png` show it joined.
- `pony-tuft-old-own-after.jpg` crops the join from all three.
- `shots/aft-pony-cla-c004/…-t120.png` (Classic) is intact.

**Owner check.**
- Build ≥ this one, Remastered, HD on.
- Load `2026-12-13_0139_kami01` (Thunder Plains Agency) and orbit close around Kimahri.
- The beard is closed under the chin, and the ponytail tuft stays on the end of the stick.

## 3. Rikku's braid tassels: fixed

**Cause.**
- c107 has 4 feather cards: prims 7–10, cloth pieces 305/304/205/204.
- They are red 1.0 with no pin row, and they hang 0.018 off the braid tips (p5/p6 = 105/104).
- B245 takes the braids into the hair surface (driven by the hair spring).
- The feathers failed `IsHeadSheet`, so they stayed on the low-cloth transfer and followed the low pieces 302/102/202.
- So they left the tips, and each braid ended in a blunt stub.

**Change.** This is the rule that decides the geometry: a pin-free card hung from a taken sheet is taken with it, and this repeats until nothing more is added.
- `Runtime/Look/Hair/HairSurface.cs:69` adds `HungReach = .04` (× head collider radius, so 0.034 for Rikku).
- `HairSurface.cs:75-123` adds `AddHungSheets`.
  - It uses a hash grid of the taken sheets' vertices.
  - It takes only cards with no vertex at red ≤ 76.
  - It loops until nothing more is added.
- `Runtime/ClassicLibrary.cs:741,752,758`: the `IsHeadSheet` rejects are collected into `loose`, and `AddHungSheets` runs after the loop.

**Census (15 models, c001–c008 and c101–c107, reach 0.034).**

| model | pin-free card touching another sheet | touches a taken sheet? | taken now |
|---|---|---|---|
| c107 | p7, p8, p9, p10 (feathers) | yes (braids p5/p6) | 4 |
| c104 | p14 (211) | no (p3 is not taken) | 0 |
| c004 | p11 (209) | no | 0 |
| c007 | p9 (302) | no | 0 |
| others | none | – | 0 |

**Proof.**
- Player log before: `c107 part 1 slots [4,5] … verts 484->792`.
- Player log after: `slots [4,5,6,7,8,9] acquired [4,5,6,7,8,9] verts 484->920`.
- Low detail and Classic are unchanged: `c007 … acquired [0,6,9,10,11,12]` in both runs.
- Pictures I judged from:
  - `rk-tip-before.png` (before): a blunt stub, no feather.
  - `shots/aft2-rk-hd-c007/closeup-c007-02-t180.png` (after): red tassels on both braid ends; crop `rk-tip-after.png`.
  - `shots/aft-rk90-hd-c007/…-t090.png` (side).
  - `shots/aft2-rk-low-c007/…-t180.png` and `aft-rk-low` (normal detail, no change).
  - `shots/aft-rk-cla-c007/…` (Classic, no change).

**Owner check.**
- Build ≥ this one, Remastered, HD on.
- Load `2026-12-13_0140_kami01_2` and look at Rikku from behind.
- Both braids end in their red feather tassels, which swing with the braid tips.

## Tests

| test | what breaks it | how it fails |
|---|---|---|
| `HairSurfaceTests.FreeCardsHungFromATakenSheetAreTakenTransitivelyButPinnedAndDistantCardsAreNot` | rule off (`return 0` on entry) | `Expected: 2 But was: 0` |
| `HairStackTests.PlayerLayoutCensusOnTheRealPartyModelsPinsWhatShips` (HairStackTests.cs:1178-1202, real models) | rule off | `c107 hung cards Expected: 4 But was: 0`; any new hung card on another model fails too |

The unit test also covers three other cases: pinned cards are never taken, distant cards are never taken, and nothing is taken when no sheet is taken or the reach is too short.

The rule-off run gave 23 tests, 21 passed and 2 failed (`.scratch/unity-EditMode.gI2jEDi0.xml`).

## Checks (on 32d1e78a9)

- `tools/unity.sh check`: FFXU compile ok.
- EditMode `Hair|Pose|Cloth|HdFaces|ModelDetail`: 234/234 passed, with `FFXU_HD_CENSUS_DIR` set (`.scratch/unity-EditMode.viyhV7Uv.xml`).
- Sweep `7 15 27` on x-left: 3/3 PASS, with exact map/update matches. Worst mean RGB difference 9.226/255.
- Cost on x-boss, owner save kami01, `--selftest-hair-cost=5 --hair-cost-split`:
  - 0 B in every active frame (2778, 2757, 2789, 2563 and 2584 frames).
  - The driver took 0.048 ms with 6 actors.
- Hair surface prep, c107 main thread (`hair surface prep` log lines):
  - Before: 15 runs, 48.7–70.0 ms, median ≈ 56.
  - After: 6 runs, 54.8–63.3 ms, median ≈ 58.
  - The difference is within run-to-run spread. The new rule only scans a 24-vertex card.
  - c104 and c102 did not change.

## Files shared with B246

- **`ClassicLibrary.cs` (`ApplyHairSurfaces`)**
  - B246 moves this loop to `HairSource.cs:~305-320`, so this file will conflict when B246 lands.
  - To resolve: keep B246's version, and in its `IsHeadSheet` branch add `loose.Add(item.Submesh)`.
  - Then, after the loop, call `HairSurface.AddHungSheets(snapshot, loose, acquired, slots, HairSurface.HungReach * head.Profile.HeadColliderRadius)`.
  - `AddHungSheets` is pure: it uses only the snapshot, a Dictionary and Vector3, so it can run on B246's worker thread.
- **`HairSurface.cs`**: B246 adds 22 lines elsewhere in this file. My additions merge cleanly next to them.
- **`HairStackTests.cs`**: both lanes edit it, in different tests.

## Clean-up

- x-left and x-boss run folders were cleaned with `clean --all`.
- The owner save copies were removed from both boxes.
