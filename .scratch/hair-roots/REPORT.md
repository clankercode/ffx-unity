ready 8b498718

## Root cause and fix

### Class cause (all 7 party members, `c001..c007` and `c101..c107`, battle & field)
- `PartyHairMeshPrep.ComputeVertexWeights` (`unity/FFXUnity/Assets/FFXU/Runtime/Look/Hair/PartyHairMeshPrep.cs`) previously took a single global highest hair vertex `hairMinY` across the entire model and pinned only vertices within `CrownPinDepth` (`0.42..0.55` game units) of `hairMinY`.
- Whenever a character has hair rising above their hairline — Rikku's high ponytail (`Y=-16.54`) above her forehead fringe (`Y=-15.65`), Lulu's tall updo (`-17.97`) above her bangs (`-16.85/-15.72`), Tidus's upper spikes (`-18.15`) above bangs (`-16.81`) and nape (`-15.87`), Yuna's crown (`-16.11`) above side/front cards (`-14.84..-14.28`), Auron's crown (`-19.28`) above side locks (`-18.53`), Kimahri's crown (`-21.98`) above brow/side tufts (`-21.29..-19.83`), and Wakka's opaque pompadour core — every lower strand's scalp roots received `0.20..1.00` chain weight.
- In battle, Rikku's energetic idle animation drove `PartyHairRuntime`'s front chain (`maxDisplacement=0.28`, `gravity=3.0`), shifting her fringe's scalp roots by `0.1255` units (`60%` of tip sway) off her forehead.

### General fix
- `PartyHairMeshPrep.AnalyzeStrands` & `Prepare` (`unity/FFXUnity/Assets/FFXU/Runtime/Look/Hair/PartyHairMeshPrep.cs:93-745`):
  - Welds hair submesh vertices within `WeldTol = 2e-3` across 3×3×3 neighbor cells (`FindOrAddWeldedVertex`) into connected strand components (`HairStrandComponent`), excluding degenerate `<4`-vertex shards, eye-plane eyelashes, and below-head collar fringes.
  - Builds a spatial hash of the character's opaque head/scalp mesh (`OpaqueGridCell = 0.25`, `DistOpaque`) and anchors every strand's scalp roots strictly to weight `0` with cross-submesh root precedence (`vertexPinned`):
    1. Bone-seam vertices sharing triangles with non-head bones (neck/eyelid seams).
    2. Opaque-scalp-welded hairline vertices (`d <= 0.025`, `>= 2` verts), supplemented by `AnchorMultiBinHairline` for unpinned scalp-adjacent bins (`d <= 0.16`) on wide HD bangs/temple arches (e.g. `c106`, `c107`) without pinning swept-up tips off the skull.
    3. 3D skull-base radial fans (e.g., Rikku's ponytail crown).
    4. Multi-bin curved outer hairlines (`0.16` bin width, 2..12 bins) so arched bangs/fringe cards stay pinned from center forehead to temples.
    5. Wakka bandana-line pinning for upright pompadour clusters.
  - Runs multi-source binary-heap Dijkstra geodesic distance from each strand's root vertices along welded triangle edges, mapping normalized geodesic length `t` to a C1 quadratic cantilever `t^2 * clamp01(maxGeo / 0.75)` distributed across the 4 chains by `ComputeStrandVertexWeights` and baked once into `UV4`/`UV5` at mesh-prepare time.
- `HighDetailClothRetarget.ApplyDisplacementUvs` (`unity/FFXUnity/Assets/FFXU/Runtime/Look/ModelDetail/HighDetailClothRetarget.cs:376-492`) + `PartyHairMeshPrep.ComputeDisplacementRootPinFactors` (`PartyHairMeshPrep.cs:887-1055`):
  - Applies the same geodesic scalp-root pin factor (`0` at opaque-scalp contacts `d <= 0.025` and bone seams, ramping smoothly as `t^2` over `0.50` geodesic units to `1`) onto swapped HD field displacement targets (`c105`, `c106`, `c107`), eliminating scalp-root drift on Rikku `c107` prim 13 (`0.2411 -> 0.0000`, 49 scalp contacts, `maxTipMask=1.000`) and Wakka `c105` (`0.0413 -> 0.0000`, 638 scalp contacts, `maxTipMask=1.000`) while keeping full tip sway.
- `PartyHairRootsSelfTest` (`unity/FFXUnity/Assets/FFXU/Runtime/Look/Hair/PartyHairSelfTest.cs:251-1102`): added `--selftest-hair-roots` (measures per-character strand and independent geometric scalp-contact root & tip offsets across Remastered/Classic at 1×/2×/4×, `--hair-roots-expect-pinned`, and non-dropping 60 fps close-up clip capture via `--hair-roots-clip`). Editor-only GLB loader helper is `#if UNITY_EDITOR` stripped from player builds.
- `HairLaneTests.cs` (`unity/FFXUnity/Assets/FFXU/Tests/EditMode/HairLaneTests.cs`): added synthetic tests (curved fringe, wide sparse-contact bangs, 3D radial fan, Wakka bandana & cross-submesh root precedence, eyelash/seam/collar exclusion) plus independent real-GLB census tests covering all 14 party models (`c001..c007`, `c101..c107`) and swapped HD displacement targets (`c005->c105`, `c006->c106`, `c007->c107`).

## Root-offset measurements (before vs after)

### Battle (`/btlmap/kami/kami00_a/`, `--devsave=52 --battle=34,0,0`)
All values are max scalp-root displacement from the skinned head-bone position in game units (`maxRootOff`; Remastered 1× / 2× / 4×; Classic was `0.0000` for every character before and after).

| Character | Model | Strands | Before Rem (1× / 2× / 4×) | After Rem (1× / 2× / 4×) | After Max Tip (1×) | After Classic |
|---|---|---:|---|---|---:|---:|
| Tidus | `c001` | 178 | 0.1473 / 0.1469 / 0.1450 | 0.0000 / 0.0000 / 0.0000 | 0.2214 | 0.0000 |
| Yuna | `c002` | 14 | 0.1332 / 0.1313 / 0.1290 | 0.0000 / 0.0000 / 0.0000 | 0.1651 | 0.0000 |
| Auron | `c003` | 8 | 0.1167 / 0.1017 / 0.1138 | 0.0000 / 0.0000 / 0.0000 | 0.1942 | 0.0000 |
| Kimahri | `c004` | 7 | 0.1943 / 0.1965 / 0.1956 | 0.0000 / 0.0000 / 0.0000 | 0.2210 | 0.0000 |
| Wakka | `c005` | 28 | 0.1676 / 0.1677 / 0.1660 | 0.0000 / 0.0000 / 0.0000 | 0.1600 | 0.0000 |
| Lulu | `c006` | 6 | 0.0970 / 0.0950 / 0.0946 | 0.0000 / 0.0000 / 0.0000 | 0.1439 | 0.0000 |
| Rikku | `c007` | 2 | 0.1255 / 0.1251 / 0.1240 | 0.0000 / 0.0000 / 0.0000 | 0.2597 | 0.0000 |

Rikku's front fringe specifically (`frontRootOff` / `frontTipOff`): before `0.1255 / 0.2108` (`maxRootW=0.5818`), after `0.0000 / 0.2447` (`maxRootW=0.0000`, verified live on `8b498718` including independent geometric scalp-contact & bone-seam probes).

### Field (Remastered vs Classic, standard `c00x` & HD `c10x`)
- `kami01` (`--devsave=52`, **all 7 party members** `c001..c007` live at once): every character `maxRootOff=0.0000` across Remastered 2×/4× and Classic 1×/2×/4×, with healthy Remastered tip sway — Tidus `0.0677`, Yuna `0.1102`, Auron `0.0454`, Kimahri `0.0722`, Wakka `0.0317`, Lulu `0.0958`, Rikku `0.0783` (`frontTipOff=0.0721`).
- `kami01` HD (`--devsave=52 --high-detail-field-models=on`, swapped `c101..c104`, `c106`, `c107` live at once): every character `maxRootOff=0.0000` (Classic `0.0000`), with active Remastered tip sway — `c101` `0.0458`, `c102` `0.1600`, `c103` `0.0406`, `c104` `0.0848`, `c106` `0.1076`, `c107` `0.1168` (`frontTipOff=0.0797`).
- `hiku08` (`--devsave=105`, standard `c00x`): Tidus `0.0403 -> 0.0000` (tip `0.0442`), Wakka `0.0354 -> 0.0000` (tip `0.0165`), Rikku `0.0373 -> 0.0000` (tip `0.0440`), Lulu `0.0742 -> 0.0000` (tip `0.0777`), Yuna `0.0706 -> 0.0000` (tip `0.1102`); Classic `0.0000` for all.
- `hiku08` HD (`--devsave=105 --high-detail-field-models=on`, swapped `c10x`): `c101` Tidus `0.0143 -> 0.0000`, `c107` Rikku `0.0385 -> 0.0000`, `c106` Lulu `0.0537 -> 0.0000` (tip `0.0845`), `c102` Yuna `0.0493 -> 0.0000` (tip `0.1242`); Classic `0.0000` for all.
- `kino07` (`--devsave=44`, Yuna trailing check): Yuna `0.2111 -> 0.0000` while `maxTipOff=0.3941` (`meanTipOff=0.3135`, bob still trails smoothly), Lulu `0.0828 -> 0.0000` (tip `0.0940`), Tidus `0.0411 -> 0.0000` (tip `0.0357`).
- `luca01` (`--devsave=30 --hair-roots-warp=107,0`, Wakka ×4 check): Wakka `0.1674 (2×) / 0.0413 (4×) -> 0.0000 / 0.0000`, with pompadour steady at 4× (`maxTipOff=0.0120`, `meanTipOff=0.0040`).
- Offline 14-model real-GLB census (`AllFourteenPartyModelsPinEveryStrandRootOnRealGlbs`, `c001..c007` + `c101..c107`, 659 strands, 10,818 root vertices): `maxRootW=0.0000` plus independent opaque-scalp (`d <= 0.025`) and bone-seam contacts `= 0.0000` on all 14 models (`maxTipW=0.850..1.000`); swapped HD displacement census (`SwappedHdDisplacementTargetsPinEveryScalpRootOnRealGlbs`): `c005->c105` (`0.0000` across 638 scalp contacts, tip `1.000`), `c006->c106` (`0.0000` across 68 scalp contacts), `c007->c107` (`0.0000` across 49 scalp contacts, tip `1.000`).

## Pictures and 60 fps clips
- Before 60 fps close-up clip (Rikku `c007`, battle `kami00_a`, 180 frames): `.scratch/hair-roots/before_rikku_battle.mp4`
- After 60 fps close-up clip (Rikku `c007`, battle `kami00_a`, 180 frames): `.scratch/hair-roots/after_rikku_battle.mp4`
- Before/after 2×2 close-up comparison still: `.scratch/hair-roots/compare_rikku_fringe.png`
- Full-frame before/after stills: `.scratch/hair-roots/before_rikku_still.png`, `.scratch/hair-roots/after_rikku_still.png`

## Cost (`x-left --exclusive`, 3-member battle `kami00_a`, Rikku/Tidus/Yuna, 1861×1024 Vulkan)
- Command: `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hair-roots tools/xleft.sh run --exclusive --timeout 240 -- --devsave=52 --battle=34,0,0 --party=06000102030405ff --selftest-hair-cost=8 --assume-focus`
- `GPU during the run: others 0.5% on average, 1.1% at most (04:42:28 gnome-shell:1.1), over 22 samples; GPU busy 52% on average; shader clock 800-1315 MHz, memory clock 100-875 MHz; box CPU busy 26% on average, 33% at most`
- `off-1`: mainWork 2.60 ms (p95 5.04), render 1.33 ms (p95 1.74), gpu 2.82 ms (p95 3.16), gap 4.17 ms (p95 5.76) (1919 frames)
- `on-1`:  mainWork 2.54 ms (p95 4.87), render 1.40 ms (p95 1.77), gpu 2.88 ms (p95 3.17), gap 4.27 ms (p95 5.82) (1874 frames)
- `off-2`: mainWork 2.60 ms (p95 4.98), render 1.34 ms (p95 1.74), gpu 2.82 ms (p95 3.15), gap 4.16 ms (p95 5.72) (1921 frames)
- `on-2`:  mainWork 2.60 ms (p95 4.91), render 1.37 ms (p95 1.75), gpu 2.87 ms (p95 3.16), gap 4.24 ms (p95 5.81) (1885 frames)
- Delta (`on − off`): mainWork −0.03 ms (p95 −0.12 ms), render +0.05 ms (p95 +0.02 ms), gpu +0.055 ms (p95 +0.01 ms), gap +0.09 ms (p95 +0.075 ms).

## Checks
- `tools/unity.sh check`: PASS (`FFXU compile ok (dotnet: 15 projects)`, 0 errors, 0 warnings in changed files).
- `tools/unity.sh test EditMode "Hair|ModelDetail|Cloth|HdFaces|Anim"`: PASS (`total=82 passed=82 failed=0 skipped=0`, including independent 14-model GLB scalp-root census and swapped HD displacement-target scalp-root census).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hair-roots tools/xleft.sh sweep 7 15 27` (`8b498718`): PASS (`3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: 6.897 / 9.278` — save 7: `9.278`, save 15: `6.897`, save 27: `6.667`).
- `python3 -I tools/check-privacy.py`: `privacy: clean`.

## `.scratch/hair-roots/` inventory
- `PROMPT.md`: lane prompt.
- `REPORT.md`: this report.
- `before_rikku_battle.mp4`, `after_rikku_battle.mp4`: 60 fps close-up clips of Rikku's fringe in battle (`kami00_a`, 180 frames each).
- `compare_rikku_fringe.png`: 2×2 cropped before/after close-up comparison at battle idle peaks.
- `before_rikku_still.png`, `after_rikku_still.png`: full-frame 1280×720 before/after close-up stills.

## Lua
- No Lua changes needed (pure Unity C# hair-weight prep fix).

## Owner check
- Load a battle with Rikku in Remastered mode (e.g. `genk16_a` or any battle) and watch her forehead fringe during idle sway — the roots at her hairline stay fixed to her scalp with no gap or bobbing, while her fringe tips and ponytail still sway naturally; press F7 (Classic) and all hair motion stops cleanly.
