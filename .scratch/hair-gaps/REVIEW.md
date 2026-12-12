land
reviewed head 439dddfc8

# Review B251 hair-gaps (Opus, medium)

No fixes were needed and nothing was committed besides this file. The code under review is 37ff76dde, merged at 32d1e78a9.
The merge changed only `docs/lanes/BACKLOG.md`, so the lane's player (built at 37ff76dd) matches HEAD's code.

## Findings

1. **The rule (`HairSurface.AddHungSheets`, `HungReach = .04`) is correct.**
   - Units: the snapshot is in bind space, and the reach is `.04 × HeadColliderRadius`, the same units `IsHeadSheet` already
     uses. That is 0.034 for Rikku (radius .84). The feathers sit 0.018 from the braid tips.
   - The hash-grid cell equals the reach, so the 3×3×3 neighbourhood finds every vertex within reach.
   - The loop terminates: every pass that sets `grew` moves at least one candidate into `acquired`, the candidates are
     a finite list, and taken ones are skipped.
   - High detail does not change the scale: the rule runs on the source snapshot, before refinement.
   - Pinned cards (any vertex with red ≤ 76) are never taken, so garments and weapons with their own fixed rows keep
     their anchor.
   - Only cloth items that fail `IsHeadSheet` on the same renderer are candidates. Body parts are not cloth items, so
     the rule cannot reach them.
2. **The census matches the lane's claim.**
   - Real-model census with `FFXU_HD_CENSUS_DIR` (my run, `.scratch/unity-EditMode.h9MwStGt.xml`):
     `c107 acquired=6 hung=4`.
   - c002, c004, c007, c102 and c104 show hung=0. The census covers the three rebuilt profiles (Yuna, Rikku,
     Kimahri) at both detail levels.
   - The other 9 models never build a hair surface, so the rule cannot run on them.
   - The test asserts hung == 4 for c107 and 0 for every other model, so any new hung card on any model fails it.
3. **Normal detail and Classic are unchanged.**
   - c007 normal detail logs `acquired [0,6,9,10,11,12] verts 628->1142` both before (`rk-low`) and after
     (`aft-rk-low`, `aft2-rk-low`).
   - Classic builds no hair surface (no log line in `rk-cla`/`aft-rk-cla`), and the census asserts the Classic mesh
     is the original.
4. **Cost.**
   - c107 prep, main thread: before 48.7–70.0 ms (median ≈ 56); after, the lane's 6 runs gave 54.8–63.3 ms, and my
     2 runs gave 58.2 and 65.1 ms. All within the run-to-run spread.
   - The rule scans only the cards that failed `IsHeadSheet` (a few dozen vertices), once per mesh key, and the result
     is cached.
   - Per frame, `cost-after` with the rule on: 0 B over 2778, 2757 and 2789 frames. The driver takes 0.048 ms with
     6 actors.
5. **Kimahri: B247 fixed it, and nothing is left for the owner's report.**
   - The beard (`review/beard-old-new.png`): `gold-beard-c004 …t330` under the old garment rule (`--garment-old`)
     shows the dark slit under the chin, the same as the owner's `0139_kami01` screenshot. `aft-beard-c004 …t330` is
     closed.
   - The ponytail (`pony-tuft-old-own-after.jpg`): under the old rule the tuft is torn off the stick, as in the owner's
     `0140_kami01` screenshot. With the B247 rule and after this lane it is joined.
   - The owner's build 143 predates B247 (build 144).
6. **Nit (no change made):** `AddHungSheets` returns the count, but `ApplyHairSurfaces` ignores it. That is fine,
   because the dev log line already lists the slots.

## Tests (rule switched off: `return 0;` at the entry of `AddHungSheets`)

- Rule off, filter `FreeCardsHungFromATakenSheet|PlayerLayoutCensusOnTheRealPartyModels`: 2 run, 2 failed
  (`.scratch/unity-EditMode.itgVg5aI.xml`).
  - The unit test fails with `Expected: 2 But was: 0`.
  - The census fails with `c107 hung cards Expected: 4 But was: 0` (c107 acquired=2 hung=0).
- Rule restored (checked: 0 mutation lines left in the file): the filtered run below passes.

## Checks

- `tools/unity.sh check`: FFXU compile ok.
- `tools/unity.sh test EditMode "Hair|Pose|Cloth|HdFaces|ModelDetail"` with `FFXU_HD_CENSUS_DIR` set: 234/234 passed,
  0 failed, 0 skipped.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hair-gaps-review tools/xleft.sh sweep 7 15 27`: 3/3 PASS with 3 exact
  map/update matches. Mean RGB difference: 9.183 / 6.923 / 6.683 (worst 9.183/255).
- Live high-detail Rikku on x-boss, devsave 52 (kami01): `ffx hair surface: c107 part 1 slots [4,5,6,7,8,9]
  acquired [4,5,6,7,8,9] verts 484->920`.
  - I looked at `review/shots/rv-far-c107/closeup-c007-02-t180.png` (camera 120 back, lift −30) myself: both red
    feather tassels hang from the braid ends, with no gap.
  - The closer shots (`rv-hd`, `rv90-hd`) crop above the braid ends.
- Both boxes cleaned (`clean --all` for x-boss and x-left; 262 MB and 292 MB removed).

## B246 resolution (apply in whichever lands second)

B246 (hair-cold-prep, head 364444621) keeps **two** copies of the sheet-selection loop. Both need the B251 change:

1. **`Runtime/Look/Hair/HairSource.cs` (~lines 305-322, the worker path).**
   - Before `foreach (var item in Cloth)`, add `var loose = new List<int>();`.
   - Change `else if (!HairSurface.IsHeadSheet(snapshot, …)) continue;` to a block that runs
     `{ loose.Add(item.Submesh); continue; }`.
   - After the loop, before `if (slots.Count == 0) continue;`, add
     `HairSurface.AddHungSheets(snapshot, loose, acquired, slots, HairSurface.HungReach * head.Profile.HeadColliderRadius);`.
2. **`Runtime/ClassicLibrary.cs` `ApplyHairSurfaces` (B246's version, ~lines 826-845, the synchronous path, which
   still runs).**
   - Keep B246's version: its `HairPrepCost.Mark()/Add(Select)` and `primaryPlan` lines.
   - Apply the same three edits with `data` in place of `snapshot`.
   - Put the `AddHungSheets` call inside the `Select` cost span, that is, before `HairPrepCost.Add(HairPrepCost.Select, select);`.
3. **`HairSurface.cs`** merges cleanly: B246's additions are elsewhere in the file.
4. **`HairStackTests.cs`**: keep both sides. B251's change is the `hung` counter and assert in
   `PlayerLayoutCensusOnTheRealPartyModelsPinsWhatShips`.

To verify after merging:
- Run the census with `FFXU_HD_CENSUS_DIR` set. It must show `c107 acquired=6 hung=4`.
- Also run B246's worker-vs-sync equality test, if it has one. A path missing the edit gives c107 acquired=2, and the
  worker and sync paths then disagree.

## Follow-ups

- None needed for landing.
- Optional: the `--pose-closeup` defaults (distance 55-60) crop Rikku's braid ends. Distance 120 with lift −30 frames
  them, and the owner-check stills could use that.

## Owner check

Build ≥ this one, Remastered, HD on.
- Load `2026-12-13_0140_kami01_2` (Thunder Plains Agency) and look at Rikku from behind. Both braids end in their red
  feather tassels, which swing with the tips.
- In `2026-12-13_0139_kami01`, orbit close around Kimahri. The beard is closed under the chin, and the ponytail tuft
  stays on the end of the stick (fixed by B247, build 144).
