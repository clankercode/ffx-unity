ready fec189df

# B199 flora-rooms: grass only where the room is grassy

## Cause & Fix
`genk16` grew 86,220 blades, 20,931 cover plants, 800 flowers, and 53 moss mats on stone because 3 ground mats passed `FoliageRules.Classify` as `Ground` (`#30` cracked green flagstones, `#29` cracked emerald slabs, `#24` sand/cobbles), also tripping `FloraMoss.IsNaturalRoom`. Across 224 `/map/*` rooms, the same rules grew grass on brown dirt (`kino04`), cyan marble (`guad00`, `bjyt10`, `dome03`, `dome07`), cracked indoor stone (`guad06`, `lchb13`, `lchb14`), and rock/root mats (`bsil02`, `mihn02`, `klyt00`).

General fix (no room lists; C#/HLSL only—hot-path texture probe, ceiling ray/cell math, instanced shaders):
- `FoliageRules.cs:38-44,109-130,174-260` (+ `tools/foliage-census.py`): Measure `VegGreenShare` (56–120°), `CyanShare` (120–180°), `DarkCreviceShare`, `DarkTailRatio`, `DeepDarkShare`, `FineGrain`; reject tan/bronze dirt (`VegGreenShare<0.45`), cyan stone (`CyanShare>=0.25`), cracked stone/smooth paint (`IsCrackedOrSmoothNonGrass`).
- `FloraBiome.cs:91-94`, `FoliageRuntime.cs:1656-1708,1841`: Compute `IndoorFactor` first; disable outdoor ground grass/moss when `IsIndoorRoom(wind, indoorFactor)` (`wind<=0.05` or `indoorFactor>=0.85`).
- `FoliageGrass.cs:644-652`, `FoliageGrass.shader:44`, `FloraCover.shader:36`, `FloraDetail.shader:33`: Tighten per-texel vegetation mask to hue 52–128° so edges stay bare.
- Updated `Foliage/README.md`, `FoliageRulesTests.cs`, `FoliageGrassTests.cs`, `FloraTests.cs`.

## Census & Pictures
224 rooms (156 outdoor, 68 indoor; `.scratch/flora-rooms/census-before-after.md`): outdoor `ground-grass` **29→22** rooms (211→188 mats; 23 offline before `lchb13`'s indoor gate), indoor **3→0**. All 9 bad rooms dropped to 0 blades/cover/moss; liked rooms preserved (`mihn00` 6,631→6,631, `bsvr00` 46,172→46,172, `klyt00` 17 plant mats + 3,436 joints, `luca01` planters 21,743→21,743, `bsil02` cliff/dirt cleaned).
Pictures (both looks; Classic mean abs diff 0.004–0.57/255): `.scratch/flora-rooms/{before,after}/{genk16-clearing,kino04-above,guad06-floor,dome03,bjyt10,lchb13,lchb14,dome07,mihn00,klyt00,bsvr00,luca01}/`, `.scratch/flora-rooms/after/bsil02/`, plus `guad00` logs (cutscene blocks `PlayerControl`, 12,082→0 in `.scratch/flora-rooms/logs/guad00-{before,after}.log`).

## Checks & Cost
- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "Foliage|Flora|KilikaFlora|IndoorTufts"`: `Passed total=70 passed=70 failed=0 skipped=0`.
- `tools/xleft.sh --host x-left sweep 7 15 27`: 3/3 PASS (9.280 / 6.896 / 6.669; median/worst 6.896/9.280).
- `bsvr00` (`--exclusive` on `x-left`, 1861×1024, 46,172 blades, `.scratch/flora-rooms/logs/bsvr00-bench.log`):
  - `GPU during the run: others 0.5% on average, 1.1% at most (04:56:32 gnome-shell:1.1), over 31 samples; GPU busy 59% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 27% on average, 33% at most`
  - `off`: main-work 2.500 (p95 3.927), render 1.148 (p95 1.527), GPU 2.806 ms (p95 3.538), n=1907.
  - `full`: main-work 2.816 (p95 4.324), render 1.427 (p95 1.905), GPU 3.316 ms (p95 5.173), n=1647; setup 39.9 ms, 0f pop-in.
- `python3 -I tools/check-privacy.py`: `privacy: clean`. Cleaned `x-left` & `x-boss` (`clean --all`). Left in `.scratch/flora-rooms/`: cited shots, census, logs, `PROMPT.md`, `REPORT.md`.

## Owner Check
In Remastered, visit Moonflow North Bank Road (`genk16`): emerald flagstones should be bare stone while roadside plants sway. Check Mushroom Rock (`kino04`), Guadosalam/Manor (`guad00`, `guad06`), and Zanarkand Dome (`dome03`) stay bare, while Mi'ihen (`mihn00`), Kilika (`klyt00`), and Besaid (`bsvr00`/`bsil02`) keep full grass and Classic is unchanged.
