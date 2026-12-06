ready f1cce9df

## Rule (Remastered only; Classic untouched, no room lists)

- **`PathPavingRules.ComputeJointPlantDensityScale(bool naturalRoom, float indoorFactor)`** (`PathPavingRules.cs`):
  - Returns `0` if `!naturalRoom` (towns, boardwalks, ships, lobbies, temples, desert/snow/metal) or `indoorFactor >= 0.85` (`MaxJointPlantIndoorFactor`).
  - Returns `1.0` in open natural outdoor rooms (`naturalRoom && indoorFactor == 0`), keeping Kilika's woods/road, Besaid's village/paths, and Mi'ihen's road bit-for-bit unchanged.
  - Linearly tapers `1 - indoorFactor / 0.85` in partly enclosed natural rooms.
- **`FloraJointPlants.ComputeData` & `FoliageRuntime.RunWorker`**: accept `densityScale`, skip `ExtractedPathSource` collection and `ComputeData` completely when `scale <= 0` (`0.00 ms` worker/upload), reset `BuildMs = 0` in `FloraJointPlants.Clear()`, and expose `FoliageRuntime.JointPlantsComputeMs` (logged in `FoliageRuntime` and `FoliageSelfTest`, with dev-only `--flora-legacy-joints` for before/after timing). Updated `Runtime/Look/Foliage/README.md`. Stayed in C# (worker-thread mesh scatter, no UI/gameplay rule for Lua).
- **Covered-spot decision (`MarkCeilingTriangles` cells):** kept room-level gating without per-cell stripping inside open natural rooms. Across all 224 rooms, only 137 plants in 5 open natural rooms sit under solid overhead cells (`klyt00` 80/3382 under forest arches/branches, `bsil03` 20/399, `bsvr00` 18/110 under hut eaves, `bsil02` 13/61, `bsvr01` 6/47); stripping them would regress Kilika woods and Besaid village paths, while the room rule already clears 100% of indoor/temple/town/ship/lobby rooms.

## Cross-room census (all 224 3D field rooms, 0 errors)

Full per-room JSON: `.scratch/indoor-tufts/census_all224.json` and `census-summary.json`.
- **Before:** 113 rooms with joint plants (`29,629` total: `16,997` tufts / `8,450` moss / `4,182` ferns).
- **After:** 13 rooms with joint plants (`8,535` total: `4,849` tufts / `2,493` moss / `1,193` ferns).
- **Changed (`100` rooms -> `0`):**
  - **Indoor natural (`2`, caught by `IndoorFactor`):** `guad00(325:240t/85m/0f,ind=1.00)`, `lchb13(4:3t/1m/0f,ind=1.00)`.
  - **Indoor non-natural (`38`):** `mcyt02(1174,ind=1.00)`, `dome01(1156,1.00)`, `bsyt00(1032,1.00)`, `bsyt01(724,1.00)`, `azit03(662,0.77)`, `bjyt04(476,1.00)`, `omeg00(387,1.00)`, `azit04(342,1.00)`, `klyt05(328,0.87)`, `djyt03(325,1.00)`, `bvyt11(313,0.79)`, `dome03(269,0.02)`, `djyt01(214,1.00)`, `dome07(191,1.00)`, `mcyt06(187,1.00)`, `bvyt12(125,1.00)`, `djyt07(109,1.00)`, `djyt08(95,1.00)`, `bsyt05(92,1.00)`, `djyt06(86,1.00)`, `guad06(81,1.00)`, `klyt11(73,1.00)`, `znkd05(69,0.57)`, `klyt10(43,1.00)`, `slik02(38,0.21)`, `bjyt03(26,1.00)`, `lchb04(26,1.00)`, `mtgz06(24,1.00)`, `lchb02(16,0.11)`, `lchb03(15,0.15)`, `bjyt08(14,1.00)`, `lchb05(12,1.00)`, `dome05(11,1.00)`, `mcyt05(10,1.00)`, `bsvr03(6,1.00)`, `bsvr02(4,1.00)`, `bjyt10(2,1.00)`, `swin02(1,0.24)`.
  - **Outdoor non-natural (`60`, towns/harbours/ships/stadium/desert/snow/ruins, `ind=0`):** `kino07(2029)`, `luca01(1411)`, `znkd04(1305)`, `znkd10(1253)`, `znkd07(1251)`, `mtgz01(657)`, `lmyt00(536)`, `bvyt09(528)`, `bika04(319)`, `lchb00(266)`, `znkd09(178)`, `zkrn02(172)`, `mtgz08(160)`, `omeg01(155)`, `mtgz10(154)`, `mcyt00(144)`, `lchb18(140)`, `mtgz09(131)`, `ssbt01(86)`, `hiku15(77)`, `lchb01(73)`, `klyt12(67)`, `mcyt07(67)`, `djyt00(66)`, `kino00(66)`, `bvyt13(60)`, `bjyt12(54)`, `znkd14(54)`, `ssbt02(51)`, `bsyt06(46)`, `lmyt02(46)`, `djyt09(44)`, `mtgz00(43)`, `nagi04(29)`, `bvyt00(28)`, `kami00(27)`, `sins06(27)`, `lchb07(25)`, `bika02(23)`, `dome06(23)`, `dome00(18)`, `hiku08(14)`, `klyt03(14)`, `ptkl01(14)`, `lchb06(10)`, `maca00(10)`, `slik00(9)`, `klyt09(7)`, `hiku19(6)`, `swin00(5)`, `zkrn00(5)`, `zkrn01(5)`, `mtgz02(4)`, `slik10(4)`, `znkd06(4)`, `kino06(2)`, `maca03(2)`, `genk10(1)`, `maca05(1)`, `nagi01(1)`.
- **Unchanged outdoor natural (`13`, `0` regressions):** `klyt00(3382)`, `klyt01(2253)`, `mihn01(1648)`, `bsil00(533)`, `bsil03(399)`, `bsvr00(110)`, `bsil02(61)`, `luca06(54)`, `bsvr01(47)`, `mihn00(23)`, `mihn04(12)`, `mihn02(10)`, `kino04(3)`.

## Pictures (x-left windowed, Remastered, before vs after, same spot) & worker build times

All in `.scratch/indoor-tufts/pictures/` (logs in `logs/`):
- **Indoor cleaned (0 joints after, paving relief preserved):**
  - `bsyt00-{before-after,crop2x}.png`: `1209 (698t/343m/168f) -> 0`; worker `48.02 ms -> 0.00 ms`.
  - `klyt10-{before-after,crop2x}.png` (ent 1, same-commit `--flora-legacy-joints` vs default): `56 (34t/16m/6f) -> 0`; worker `81.77 ms -> 0.00 ms`.
  - `djyt03-{before-after,crop2x}.png` (census indoor find): `368 (215t/96m/57f) -> 0`; worker `23.35 ms -> 0.00 ms`.
  - `mcyt02-{before-after,crop2x}.png` (census #1 indoor find): `937 (536t/237m/164f) -> 0`; worker `3.76 ms -> 0.00 ms`.
- **Outdoor unchanged:**
  - `klyt00-before-after.png`: `3436 (1998t/963m/475f) -> 3436` (identical); worker `17.27 ms -> 17.15 ms`.
  - `bsvr00-before-after.png`: `54 (27t/23m/4f) -> 54` (identical); worker `53.22 ms -> 4.66 ms` (12.34 ms on x-left).

## Checks & cleanup

- Merged `ffxu-dev` (`f1cce9df`); `git log HEAD..ffxu-dev` empty.
- `tools/unity.sh check` (at `f1cce9df`): `FFXU compile ok`.
- `tools/unity.sh test EditMode "KilikaWoodsTests|FloraTests|FoliageRulesTests"` (at `f1cce9df`): **45/45 passed, 0 failed, 0 skipped** (includes `JointPlantRoomRuleClearsIndoorsAndTownsAndPreservesOpenNaturalRooms` covering indoor, green-floor indoor, town, open natural, and partly covered rooms end-to-end).
- `tools/unity.sh build linux64`: `FFXU build linux64: Succeeded (0 errors)`.
- `tools/xleft.sh sweep 7 15 27`: **3/3 PASS**, exact map/update matches, mean RGB `9.090 / 6.897 / 6.667`.
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- Cleaned `x-left` (`939M`) and `x-boss` (`722M`) with `clean --all`, plus local temporary players/logs.
- Left in `.scratch/indoor-tufts/`: `PROMPT.md`, `REPORT.md`, `census_all224.json`, `census-summary.json`, `pictures/` (10 cited PNGs), `logs/` (13 cited reports).
