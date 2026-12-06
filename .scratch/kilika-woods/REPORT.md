ready 69368bfe

## Built (Remastered only; Classic exact)

- **Still air** (`FoliageWindTable`, `Foliage.hlsl`, `FoliageGrass.shader`): map-family wind table + room overrides; `_FoliageWindCalm` kills flutter/gusts in dense forests, keeping Besaid unchanged.
  - Still (`0.10`/fl `0`/sp `0.40`): `klyt`, `mcfr`. Edge (`0.14`/`0.08`/`0.48`): `guad`, `ikai`, `lmyt`, `nagi01`/`04`. Valley (`0.26`/`0.30`/`0.68`): `genk`, `djyt`, `zkrn`.
  - Coastal (`0.55`/`1.00`/`1.00`): `bsil`, `bsvr`, `bsyt`, ferry decks (`slik02`, `swin00`/`02`). Open/exposed (`0.42–0.72`): `ptkl`, `kino`, `luca`, `lchb`, `bltz`, `maca`, `nagi00`, `mihn`, `bika`, `mtgz`, `kami`, `stbv`, `cdsp`. Indoors (`0.04`): interiors, `klyt05–12`, `nagi05–06`.
- **Vines** (`FloraVines`, `FloraVine.shader`, `FloraTextures.VineAtlas`): worker-built hanging strands, twins, catenaries, and climbing vines from branch undersides, canopies, and trunks/rocks (1 draw in `FloraDrawPass`, distance fade, Low scaling); `>=3.6 m` headroom within `2.6 m` of walk mesh, water clearance, climbing continuity; sheltered woods only.
- **Paving with depth** (`PathPavingRules`, `PathRelief`, `FloraPathDetail`, `PathReliefBake`, `FloraPathMap`, `FloraPathSurface.hlsl`): 2-pass GPU Sobel normal/height/joint bake, cotangent frame, 2-step parallax, R7-shadow-modulated bevel light, crevice AO, damp sheen. Picks opaque level (`UprightShare<0.44`), non-cut/water/emissive, height `<=120`, `>=20%` walk-contact, isotropic (`Anisotropy<1.55`) paths (rejects wood `1.9–3.1`, sand, walls, sky, grass).
- **Plants between stones** (`FloraJointPlants`, `FloraJointPlant.shader`): GPU-instanced tufts, compact moss, tiny ferns inside sunk joints (`height<=0.44`, `joint>=0.42`; center `joint>=0.60`, no ferns) from `PathReliefMap`.
- **Settings**: live Graphics › **Vines** (`--vines=`) & **Path detail** (`--path-detail=`), greyed/Off in Classic (B67).
- **Why C#/HLSL not Lua**: shaders, `ClassicSurface.hlsl`, RenderGraph, and worker mesh/walk extraction lack Lua surfaces.
- **Next lane (B100 `kilika-flora`)**: unlanded; `FloraVines`/`FloraJointPlants` expose `Func<Vector3, bool>` predicates for `FloraGroundSupport`.

## Evidence & Cost (`.scratch/kilika-woods/`)

- Pictures: `pictures/klyt00-owner-{classic,before,path-only,after}.png`, `klyt00-vines-{before,after}.png`, `klyt01-{classic,before,after}.png`, `klyt01-vines-{before,after}.png`, `mcfr00-classic.png`, `mcfr00-vines-{before,after}.png`, `bsil00-{before,after}.png`.
- Clips (60 fps): `klyt00-clip.mp4` (1280×720, 245 f orbit), `klyt00-walk-clip.mp4` (save 86 walk + Lulu close-up).
- Cost (`x-left --exclusive`, 1920×1080, `klyt00` save 86, `n=2905–3090`, mean/p95/p99 ms):
  - `GPU during the run: others 1.7% on average, 51.4% at most (17:12:55 FFXUnity.x86_64:51.3,gnome-shell:0.1), over 30 samples; GPU busy 52% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 25% on average, 32% at most`
  - `before-r12`: main `2.455` (`5.515`/`5.982`), render `0.799` (`1.128`/`1.235`), GPU `2.722` (`3.801`/`3.826`).
  - `+vines+path`: main `2.469` (`5.563`/`6.005`), render `0.854` (`1.202`/`1.305`), GPU `2.779` (`3.935`/`3.966`) (**delta: main `+0.014`, render `+0.055`, GPU `+0.057` ms**).
  - Setup (`klyt00`): `49.6` ms main (`76` f); R12 uploads: bake `0.4`, joints `0.63`, vines `2.15` ms (compute off-thread).

## Checks

- `tools/unity.sh check`: pass. `tools/unity.sh test EditMode`: **1493 passed, 0 failed, 7 skipped** (6/6 `KilikaWoodsTests`).
- `tools/xleft.sh sweep 7 15 27`: **3/3 PASS** (`6.908 / 9.243`).
- Kept: `REPORT.md`, `pictures/`, `reports/`, clips; save copies, exports, remote runs deleted.
