review indoor-tufts: land
857725d5

Reviewed `lane/indoor-tufts` at `857725d5` (code at `f1cce9df`; `git log HEAD..ffxu-dev` empty). No real bugs found in the lane's code — no fix commits needed. Classic untouched, no room lists, privacy clean, `upstream/` untouched.

## Findings

No blocking or code bugs found. Verified every changed file (`PathPavingRules.cs`, `FloraJointPlants.cs`, `FoliageRuntime.cs`, `FoliageSelfTest.cs`, `Runtime/Look/Foliage/README.md`, `KilikaWoodsTests.cs`):

- **Isolation & state cleanup:** When `ComputeJointPlantDensityScale` returns `0`, `FoliageRuntime.RunWorker` skips `ExtractedPathSource` collection and `FloraJointPlants.ComputeData` (`worker 0.00 ms`). `DropRoom()` runs before every `BeginRoom()`, and `FloraJointPlants.Clear()` releases `_buffer`, clears `_groups`/`_samples`, and resets counts and `BuildMs = 0` (`aad70084`). Verified live on a `klyt00 (3436 joints) -> znkd10 (0 joints)` transition: `joints 0 (0t/0m/0f, worker 0.00ms, up 0.00ms)` (note the implementer's earlier `.scratch/indoor-tufts/logs/` predated `aad70084` and still showed stale `up 0.43–0.79 ms`; at `857725d5` it is `0.00 ms`).
- **Nothing else changed:** Moss, path relief (`PathMaterials`, `PathUniqueBaked`, relief scales), foliage, bushes, underwater, detail, and vines are identical in every room checked (e.g. `klyt01` before vs after: identical `623` joints, `9970` cover, `111m` moss, `58` bushes, `1543` detail, `324` vines, `18m` paths).
- **Rule edges (`0..0.85` taper & `0.85` cutoff):** Across all 224 rooms, **0 rooms** with paving are `naturalRoom == true` with `0 < indoorFactor < 0.85` (`genk16` is the only natural room in that range at `0.044`, with `0` paved mats). Every room in `(0, 0.85)` with joint plants (`azit03` 0.77, `bvyt11` 0.79, `znkd05` 0.57, `dome03` 0.02, `lchb02/03`, `slik02`, `swin02`) has `naturalRoom == false`, so **neither `azit03` (0.77) nor `klyt05` (0.87) keeps any plants** — confirmed live (`azit03`: `687 -> 0`; `klyt05`: `364 -> 0`). Checking all 329 rooms in `room-graph.json` shows no adjacent transition crosses the `0.85` cutoff; all 8 transitions from kept to 0 are real outdoor-natural ↔ indoor/town/temple boundaries (`bsvr00↔bsyt00/bsvr02`, `bsvr01↔bsvr03`, `klyt00/01↔klyt03`, `luca06↔luca01`, `kino04↔kino07/djyt00`). Only 2 natural rooms hit `indoorFactor >= 0.85`: `lchb13` (Luca locker room green carpet, `4 -> 0`) and `guad00` (Guadosalam tree-canopy town, `ind=0.997`, `ceil=0.64`, `sky=False`: loses `201` live / `325` census joint tufts on 2 overgrown paths while keeping its `12,082` grass blades, `2,122` cover ferns/clovers, and `97` moss mats).

## Outdoor-room decisions (all 60 non-natural rooms with `ind == 0`)

Every kind is right to drop to 0 (`IsNaturalRoom` needs no change). Before/after pictures on `x-left` windowed (Remastered) in `.scratch/indoor-tufts/review/pictures/` (logs in `review/logs/`):

- **Dream Zanarkand, towns, harbours, stadium, bridges (`14` rooms, `6,036` census):** `znkd04/07/09/10/14` are futuristic neon Dream Zanarkand (not ruins), plus Luca (`luca01`, `lchb*`), Port Kilika (`ptkl01`), Bevelle (`bvyt00`), Al Bhed Home (`bika04`). **`znkd10-before-after.png` / `znkd10-crop2x.png`**: BEFORE sprouted a green fern out of a metal harbor gangplank beside a neon bollard (`1294 -> 0`, `worker 19.79 -> 0.00 ms`). Decision: **0 belongs.**
- **Ships & Airship (`9` rooms, `253` census):** `ssbt01/02`, `hiku08/15/19`, `slik00/10`, `swin00`, `genk10`. Decision: **0 belongs.**
- **Indoor Chambers of the Fayth / dungeons / Sin / underwater with `ceil < 0.25` (`14` rooms, `1,259` census):** `bvyt09` (Via Purifico), `omeg01`, `klyt12`, `mcyt07`, `bvyt13`, `bjyt12`, `bsyt06`, `lmyt02`, `djyt09`, `dome00/06`, `sins06`, `klyt09`, `kino06`. Their ceilings are absent or >45 m high (`IndoorFactor == 0`), so `!naturalRoom` is the only gate keeping grass out of all 7 Chambers of the Fayth. Decision: **0 belongs.**
- **Snow, ice & desert (`11` rooms, `1,329` census):** `mtgz00/01/02/08/09/10`, `mcyt00`, `maca00/03/05`, `bika02`. **`mtgz01-before-after.png`**: BEFORE sprouted green ferns out of snow-dusted glacier rock on Mt. Gagazet (`691 -> 0`, `worker 28.58 -> 0.00 ms`). Decision: **0 belongs.**
- **Barren cliffs, dead ruins, storm plains & temple exteriors (`12` rooms, `2,953` census):**
  - Mushroom Rock Road (`kino07`, `kino00`): **`kino07-before-after.png` / `kino07-crop2x.png`** shows dry sandy dirt and bare cliff rock (`0` grass, `1` 72-tri leaf part); BEFORE put ferns on bare cliff rock behind Tidus (`1683 -> 0`, `worker 21.45 -> 0.00 ms`). Decision: **0 belongs.**
  - Zanarkand Ruins (`zkrn00/01/02`, `znkd06`): **`zkrn02-default-before-after.png` / `zkrn02-ruins-before-after.png`** shows charred, dead night-time rubble with pyreflies and zero living plants in the game's art (`395 -> 0`, `worker 13.17 -> 0.00 ms`). Decision: **0 belongs.**
  - Thunder Plains (`kami00`, x-left `36 -> 0`): scorched storm wasteland, zero vegetation. Decision: **0 belongs.**
  - Remiem Temple (`lmyt00`, `562 -> 0`), Djose Temple bridge (`djyt00`, `70 -> 0`), Kilika Temple steps (`klyt03`, `13 -> 0`, 0 px in view), Calm Lands gorge (`nagi04/01`, `30 -> 0`): barren stone/dirt structures (`lmyt00` is a cavernous canyon temple; `djyt00` had a lone fern in the middle of a clean stone bridge). Decision: **0 belongs.**
- **Natural outdoor rooms preserved (`13` rooms, `0` regressions):** Besaid (`bsil00/02/03`, `bsvr00/01`), Kilika woods/road (`klyt00/01`), Mi'ihen (`mihn00/01/02/04`), `luca06`, `kino04` all remain at `scale = 1.0`.

## Census spot-check (`census_all224.json` vs live `--flora-legacy-joints` / default)

| Room | Census (`nat`, `ind`) | Live (`ind`) | Census before → after | Live before → after | Verdict |
|---|---|---|---|---|---|
| `kino07` | `False`, `0.00` | `0.00` (`ceil=0.01`) | `2029 → 0` | `1683 → 0` | match (live water cull at `y=3.6`) |
| `znkd10` | `False`, `0.00` | `0.00` (`ceil=0.12`) | `1253 → 0` | `1294 → 0` | match |
| `mtgz01` | `False`, `0.00` | `0.00` (`ceil=0.00`) | `657 → 0` | `691 → 0` | match |
| `azit03` | `False`, `0.77` | `0.77` (`ceil=0.52`) | `662 → 0` | `687 → 0` | match |
| `klyt05` | `False`, `0.87` | `0.87` (`ceil=0.56`) | `328 → 0` | `364 → 0` | match |
| `zkrn02` | `False`, `0.00` | `0.00` (`ceil=0.00`) | `172 → 0` | `395 → 0` | match (live splits 5 vs 2 paved mats) |
| `kami00` | `False`, `0.00` | `0.00` (`ceil=0.01`) | `27 → 0` | `36 → 0` | match |
| `klyt01` | `True`, `0.00` | `0.00` (`ceil=0.02`) | `2253 → 2253` | `623 → 623` | match (live `OnGround` walk filter) |

100% agreement on room classification, `indoorFactor`, and gate verdicts across all 8 spot-checked rooms.

## Checks

- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode 'KilikaWoodsTests|FloraTests|FoliageRulesTests'`: **45/45 passed, 0 failed, 0 skipped**.
- `tools/unity.sh build linux64`: `FFXU build linux64: Succeeded (0 errors)`.
- `tools/xleft.sh sweep 7 15 27`: **3/3 PASS**, 3 exact map/update matches, mean RGB `9.381 / 6.897 / 6.669`.
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- Cleaned `x-left` (`1.1G`) and `x-boss` (`1.1G`) with `clean --all`, plus local temporary players/logs.
- Left in `.scratch/indoor-tufts/review/`: `pictures/` (7 cited PNGs) and `logs/` (18 cited reports).

## Follow-ups

- Pre-existing R12 note (outside B126): `FloraVines.Clear()` does not reset `BuildMs` (observed `vines 0 ... up 2.79ms` after leaving `klyt00`).
- Optional: add an EditMode assertion that `FloraJointPlants.Clear()` resets `BuildMs` to `0`.
