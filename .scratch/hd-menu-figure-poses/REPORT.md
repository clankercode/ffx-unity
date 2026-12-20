ready e1eb3d53f

# B571 hd-menu-figure-poses

## Step 1: menus were already right, so steps 2-3 were skipped
No menu figure draws HD Auron (c103). Checked on x-boss, headless, Remastered, with HD field models on:
- party picker and formation: `ResolveMenuModel` (battleHd:false) keeps c003;
- reserve portraits use the battle rule (only c002→c102 and c007→c107);
- the loading showcase stages c001-c007 straight from `PartyModelCache`; logged picks were c002, c005 and c001.

Pictures are all in `.scratch/hd-menu-figure-poses/pics/before/`. There are no "after" pictures because no runtime code changed.
- `picker-hd-status.png`, `picker-hd-status-b.png`, `picker-hd-use.png`, `picker-hd-status-small.jpg`: picker, Auron c003 (devsave 82)
- `reserve-hd.png`, `reserve-hd-portraits-x3.png`: swap-list portraits (devsave 52)
- `loading-showcase-c002.png`, `loading-showcase-c002-run2.png`: showcase Yuna (the other HD member)
  - the headless frame is nearly empty, so the proof is the `ffx showcase pick` lines in `.scratch/xleft/20261220-151517-60893.log` and `-151630-111950.log`
  - that check printed FAIL only because the headless screen was up too briefly to picture all pools

Decision: no shared helper, because no menu path can reach a field-only pose set. Instead, a tripwire test, `ModelDetailTests.MenuFiguresNeverShowTheFieldOnlyHdModel`:
- covers c001-c008 under classic/HD/X-2 Yuna;
- allows a menu or portrait figure to be only the game's model, c102/c107 or x2;
- its comment points at `WalkModel.WalkerPoseSet` if a rule ever changes.

## Step 4: census cache
- New cache: `/data/projects/ffx-unity/.scratch/landed/hd-census-cache/chr/` (61 MB): c001-c008, c043, c101-c108, c121 and x2_c001/c026/c201/c202, rig map format 3. The old cache was not touched.
- Census and lane classes with `FFXU_HD_CENSUS_DIR` set: **428 tests, 427 passed, 1 failed, 0 skipped** (`.scratch/unity-EditMode.KIT2TJ7d.xml`).
- The failure, in `ClothChainCensusTests.OutfitChainsKeepTheCrownTheLegsAndTheirSideCensus`: the c121 dress on c001/c002 walks 0.959 of a leg radius into the leg; the limit is 0.25.
  - It is pre-existing: the files are byte-identical to the x2-yuna export.
  - B534 (9ac9c7304) first gave the cloth body capsules, and its REPORT's follow-up 1 says "c121 dress walk depth 0.959, unchecked".
  - Decision: leave it for a cloth lane, since it is outside menu-figure scope.

## Checks
- `unity.sh check` ok, twice.
- `check-test-filter` ok.
- The ModelDetail rerun after the review fix: 38 passed, 3 census tests skipped (env not set).
- Merged ffxu-dev, already up to date.
- Both boxes cleaned.

## Review
Opus, medium effort: land with follow-ups (`REVIEW.md`). It confirmed no menu path reaches c103 and that the test leaks no state. Its one finding was that the guard covered c003 only; fixed in e1eb3d53f, which loops over every party model.
