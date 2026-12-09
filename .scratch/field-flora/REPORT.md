ready 23f9bf46

## Owner Reports

### 1. `2026-12-09_1952_mihn00` — Ferns on Mi'ihen Highroad
- **Cause:** `FloraBushes.cs` turned every `FoliageKind.Grass` and small `Leaf` island into a 3D tropical fern (`845` in `mihn00`), `FloraGroundCover.cs` scattered woodland ferns (`517`), `FloraJointPlants.cs` emitted crevice ferns (`3`), and `FloraDetail.cs` throttled wildflower density by total ground area including distant hills (`92` flowers).
- **Fix:**
  - `unity/FFXUnity/Assets/FFXU/Runtime/Look/Flora/FloraBiome.cs:1-136` — derives `FloraBiome` (`Field` vs `Forest`) from room wind shelter, tall canopy mats/tris vs ground/grass tris, and water (indoor rooms guarded `WindStrength <= 0.05` -> `Field`); no single-room hand list.
  - `unity/FFXUnity/Assets/FFXU/Runtime/Look/Flora/FloraGroundCover.cs:54,148,187,351` & `Resources/FloraCover.shader:46-93` — `Field` biome emits 0 ferns, using new `FieldTuftMesh` (9 arching meadow-grass blades, solid tapered geometry) + clovers.
  - `unity/FFXUnity/Assets/FFXU/Runtime/Look/Flora/FloraBushes.cs:99,117,131,329` & `Resources/FloraBush.shader:56-107` — `Field` biome emits 0 bush-ferns, converting grass/small-plant anchors into `TallGrassClumpMesh` (12 arching blades) while keeping tall shrubs.
  - `unity/FFXUnity/Assets/FFXU/Runtime/Look/Flora/FloraDetail.cs:67-115,180-210` — `Field` biome sizes density from walkable `OnGround` area (`9.0/m²`, cap `7500`) and larger blossom/seed-head scale (`0.85..1.42`).
  - `unity/FFXUnity/Assets/FFXU/Runtime/Look/Flora/FloraJointPlants.cs:111,227,252` — `Field` biome emits 0 crevice ferns (tufts instead).
  - `tools/foliage-census.py` & `.scratch/field-flora/outdoor-biome-census.md` — full census of 224 3D rooms (156 outdoor: 13 vegetated `Forest` [`bsil00/01/03/04/05/07`, `genk00/01/09/15/16`, `klyt00/01`] + 9 `mcfr*`/`klyt03`; 20 vegetated `Field` [`mihn00-08`, `bsil02/06`, `bsvr00/01`, `bika00`, `guad00/06`, `kino04`, `lchb13/14`, `luca01/06`] + `nagi00`, `kami*`).
- **Pictures:**
  - `mihn00` field before (1,365 ferns): `.scratch/field-flora/before-mihn00/00-map-mihn-mihn00-owner-field-remastered.png`
  - `mihn00` field after (0 ferns; 664 tall tufts, 845 grass clumps, 683 flowers, 1,026 seed heads): `.scratch/field-flora/after-mihn00/00-map-mihn-mihn00-owner-field-remastered.png`
  - `klyt00` jungle unchanged (`Forest`; bit-for-bit identical 17 plant parts, 202 blades, 36 cover [16f/20c], 39 bush-ferns, 3,436 joints [475f], 402 vines): before `.scratch/field-flora/before-klyt00/00-map-klyt-klyt00-foliage.png`, after `.scratch/field-flora/after-klyt00/00-map-klyt-klyt00-foliage.png`.

### 2. `2026-12-09_1959_mihn00` — No generated flora in cutscenes
- **Cause:** Neither `FoliageRuntime`, `FoliageGrass`, nor `FloraDrawPass` gates on `PlayerControl` or cutscene state; flora draws at full density in cutscenes unless cleared by the battle-return visibility bug below (the owner's log shows `mihn00` built `0 grassy ground part(s)` right after the Auron tutorial battle, just before Maechen's cutscene).
- **Fix:** Fixed via the visibility gate/rebuild below so flora survives battle returns and draws at full density in cutscenes.
- **Pictures (`mihn00` Maechen cutscene camera):**
  - Before: `.scratch/field-flora/before-mihn00/00-map-mihn-mihn00-maechen-remastered.png`
  - After: `.scratch/field-flora/after-mihn00/00-map-mihn-mihn00-maechen-remastered.png`

### 3. `2026-12-09_2009_mihn00` — Flora gone after cutscene / battle
- **Cause:** Returning from battle unparks `/map/mihn/mihn00/` while `BattleEnd` (Battle Results) is still open and FFX reports `SceneObject.Drawn = false` (`r.enabled = false`) on terrain/plant parts. `FoliageRuntime.BeginRoom` ran once while parts were disabled, saw `p.Visible == false` on all 20 ground/plant parts, generated 0 flora, and never rebuilt when `r.enabled` flipped back to `true`.
- **Fix:**
  - `unity/FFXUnity/Assets/FFXU/Runtime/Look/Flora/FloraBiome.cs:111-136` (`FloraVisibilityGate`) & `unity/FFXUnity/Assets/FFXU/Runtime/Look/Foliage/FoliageRuntime.cs:319,344-439,551-559,2085-2114` — defers `BeginRoom` while all non-sky parts are hidden (bounded timeout), tracks monotonic `RawVisible` vs flora/path-relevant parts (`RawRelevant`), and polls zero-alloc every 2 frames when hidden relevant parts exist to trigger a background rebuild once terrain/plant renderers turn on.
  - `unity/FFXUnity/Assets/FFXU/Runtime/Look/Foliage/FoliageSelfTest.cs:1375-1505` (`--foliage-return-check`): fails before fix (`--flora-legacy-visibility`: `ground=0, blades=0, cover=0, bushes=0, detail=0, passDelta=0`) and passes after (`ground=20, blades=6631, cover=1705 [0f/664t/1041c], bushes=855 [0f/845g], detail=2032, passDelta=6`, 59,850 px diff vs Classic).
- **Pictures (post-battle `mihn00` field):**
  - Before (`--flora-legacy-visibility`, 0 flora): `.scratch/field-flora/repro-before-return/return-post-remastered.png`
  - After (full field flora preserved): `.scratch/field-flora/after-return/return-post-remastered.png`

## Checks & Cost
- `tools/unity.sh check`: PASS (0 errors, on `23f9bf46`).
- `tools/unity.sh test EditMode "Foliage|Flora|KilikaFlora"`: 69/69 PASS (0 failed, 0 skipped, 3.94 s).
- `tools/xleft.sh sweep 7 15 27`: 3/3 PASS (`7`: 9.282, `15`: 6.896, `27`: 6.666; 3 exact map/update matches, all within 12/255).
- Performance cost (`--exclusive` on `x-left`, `mihn00` `1861x1024`, uncapped, 3 s x2 rounds/phase, full flora `+detail`):
  - **Before (`--flora-legacy-biome`, 600 detail):** main-work `2.309 ms` (p95 `3.846 ms`), render `1.226 ms` (p95 `1.708 ms`), GPU `2.669 ms` (p95 `4.020 ms`).
    `GPU during the run: others 0.5% on average, 1.0% at most (00:27:30 gnome-shell:1.0), over 24 samples; GPU busy 57% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 23% on average, 33% at most`
  - **After (`Field`, 2,032 detail):** main-work `2.239 ms` (p95 `3.730 ms`), render `1.250 ms` (p95 `1.736 ms`), GPU `2.673 ms` (p95 `3.973 ms`); delta `-0.070 ms` main-work, `+0.024 ms` render, `+0.004 ms` GPU mean (`-0.047 ms` GPU p95).
    `GPU during the run: others 0.5% on average, 1.1% at most (00:26:27 gnome-shell:1.1), over 24 samples; GPU busy 58% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 22% on average, 27% at most`
- Lua note: All changes are GPU-instanced procedural meshes/shaders and off-thread room analysis/visibility gating (engine/GPU internals, C#/HLSL).
- Review: Independent review pass caught and resolved 5 items (indoor wind guard in `FloraBiomeRules.Classify`, narrowed `RawRelevant` predicate to avoid prop pop-out rebuilds, `_waitingForVisibleParts` flag/black sync, `FloraDetail.Build` biome overload, hardened self-test assertions).

## Owner Check (next build)
1. Visit Mi'ihen Highroad South End (`mihn00`) in Remastered: check that the roadside has tall swaying grass tufts and small wildflowers with no ferns.
2. Fight a battle (or the Auron tutorial battle), close Battle Results, walk into Maechen's cutscene, and return to the field: check that generated flora renders during the cutscene and remains present in the field afterward.
3. Visit Kilika Woods (`klyt00`) in Remastered: check that woodland ferns and jungle flora look unchanged.

## `.scratch/field-flora/` Leftovers
- `outdoor-biome-census.md`: 156 outdoor rooms biome & generated kinds census.
- `before-mihn00/`, `after-mihn00/`: `mihn00` field & Maechen cutscene before/after stills.
- `before-klyt00/`, `after-klyt00/`: `klyt00` jungle before/after stills.
- `repro-before-return/`, `after-return/`: battle-return repro (FAIL) vs fixed (PASS) stills.
- `PROMPT.md`, `REPORT.md`.
