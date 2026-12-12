ready daa6786c8

## B245 — one driver per lock

Ordinary cards and cloth pulled matching edges apart (22 shared edges on HD Yuna). At load, rebuild just these three profiles from player meshes. Keep separate UV corners but share bind positions, tangent planes, curved subdivisions and spring guides. Fixed contacts win across draws, including new mask and scalp contacts. Ease bends near pins. Acquired sheets stop reading the cloth atlas. Existing interpolated four-chain solver, cut and teleport snaps remain. This rounds and joins split cards, not a watertight shell; pointed tips remain. First preparation is synchronous and cached.

| File:line | Change / failure caught |
|---|---|
| HairSurface.cs:43,80,167,190 | Select, join, pin, refine |
| ClassicLibrary.cs:623,704; StateView3D.cs:1732 | Cached swaps, ownership and look sync |
| ClothView.cs:800,978,1842; PartyHairRuntime.cs:191,236 | Keep segment accounting; drive all sheets together |
| PartyHairSettings.cs:60; PartyHairSelfTest.cs:149,696 | Isolated cost phases, GC, live pin/atlas probe |
| PoseSelfTest.cs:685,874 | Head camera, stride, sheet sampling |
| HairSurfaceTests.cs:35–136 | Reject split guides, flat midpoint, lost UV cut, loose transfer midpoint (red .50), sharp bend (red 1), false fringe/extent, leaked overrides and Classic sway |
| HairStackTests.cs:1174,1295 | 14 real models: wrong selection, omitted fringe, changed Classic mesh, loose pins (red 73 refined c107), overdamped tips (red .170 vs .45 minimum) |

## Evidence (beside this report, ignored)

`sheets/{Yuna,Rikku,Kimahri}-{orbit,turn}.jpg`: before/off/after, HD then battle. `PICTURES.md` indexes 36 passing sets ×121 frames, 59.82–60.11 Hz. Orbit uses live animation. Turn samples supplied walk clips on a staged half-circle without normal world-space cloth, not autonomous walking.

Rear-interior pixels below 12/255 and ≥12 darker than the darkest 3×3 off neighbor, before→after. A proxy sensitive to shading and registration, not a count of mesh holes.

| Model | Rear still | Orbit mean (peak) | Turn mean (peak) | Primary roots / acquired pins | Peak tip ×1/2/4 |
|---|---|---|---|---|---|
| c102 | 0→0 | 12.69→3.36 (87→25) | .48→.27 (17→6) | 2388 / 287 | .181/.179/.187 |
| c107 | 10→3 | .40→.47 (5→5) | 15.52→13.08 (313→285) | 801 / 812 | .075/.103/.099 |
| c104 | 0→0 | 0→0 | 1.42→.57 (31→13) | 200 / 111 | .082/.079/.086 |
| c002 | 0→0 | 0→0 | .17→.04 (5→1) | 177 / 95 | .186/.182/.167 |
| c007 | 0→0 | 1.76→2.26 (31→22) | .01→.02 (1→1) | 174 / 158 | .170/.168/.166 |
| c004 | 0→0 | 0→0 | 0→0 | 70 / 36 | .220/.220/.216 |

Yuna’s moving wedge exposes dark hair, not black: blurred luma <45 and ≥12 below off fell 6917→3.81 pixels/frame (`sheets/crown.jpg`). Kimahri’s slot exists even off: absolute black orbit mean 723→.30. Rikku’s braids reappear (`sheets/attachment.png`); lower neck orbit mask rises 2.79→27.92 mainly at the moving silhouette (`sheets/braid-max.png`), turn 14.45→5.71.

All six: max added root offset 0.0000 ×1/2/4; sheet pins 0.000000 relative to skin across both clips, zero inactive draws or competing atlas writes. Strict all-party battle passed; field failed only unchanged HD Lulu (.0200–.0218 vs .002; old path .0199 ×1, same .2741 weight).

## Cost

`--selftest-hair-cost=5 --hair-cost-split`, exclusive Vulkan 1861×1024, kami01 and battle 34. Mean/p95/p99 ms. Driver includes actor scan; no per-frame hair job, 0 B in 11,604 active frames. GPU delta is whole-frame on minus preceding off, not a draw timer. First field off includes cold spikes.

| Phase | Actors | Frames | Driver B | Hair main | Main minus waits | Render | GPU | Gap | ΔGPU mean |
|---|---:|---:|---:|---|---|---|---|---|---:|
|field off-1|0|907|0|.000/.001/.001|5.482/5.218/41.438|.722/1.138/1.496|1.969/1.977/2.102|5.515/6.059/25.983|—|
|field on-1|6|1147|0|.086/.098/.127|3.294/4.905/5.319|.692/.907/1.386|1.973/1.986/1.989|4.363/5.642/6.308|+0.004|
|field off-2|0|1166|0|.000/.001/.001|3.266/4.867/5.244|.699/.923/1.367|1.964/1.979/1.984|4.290/5.580/6.118|—|
|field on-2|6|1145|0|.087/.100/.136|3.320/4.948/5.306|.698/.930/1.323|1.974/1.986/1.990|4.370/5.672/6.449|+0.010|
|field off-yuna|0|1149|0|.001/.001/.001|3.295/4.899/5.240|.695/.901/1.361|1.966/1.978/1.983|4.355/5.649/6.215|—|
|field on-yuna|1|1172|0|.027/.032/.037|3.242/4.849/5.172|.703/.926/1.318|1.964/1.980/1.984|4.268/5.637/5.933|-0.002|
|field off-rikku|0|1145|0|.000/.001/.001|3.358/5.117/5.493|.689/.957/1.397|1.964/1.979/1.984|4.368/5.772/6.277|—|
|field on-rikku|1|1142|0|.026/.031/.038|3.289/4.829/5.231|.713/.924/1.583|1.971/1.984/1.988|4.378/5.649/6.163|+0.007|
|field off-kimahri|0|1160|0|.001/.001/.001|3.316/4.929/5.375|.694/.914/1.220|1.964/1.979/1.984|4.310/5.609/6.189|—|
|field on-kimahri|1|1133|0|.026/.032/.040|3.370/4.965/5.464|.686/.902/1.087|1.966/1.979/1.982|4.414/5.742/6.250|+0.002|
|battle off-1|0|1199|0|.000/.001/.001|2.495/3.865/4.444|1.347/1.699/1.810|2.868/3.247/3.270|4.173/5.321/5.758|—|
|battle on-1|3|1165|0|.051/.061/.085|2.522/4.002/4.507|1.353/1.683/1.845|2.940/3.258/3.292|4.293/5.415/5.879|+0.072|
|battle off-2|0|1149|0|.000/.001/.001|2.533/4.073/4.536|1.408/1.826/2.206|2.951/3.263/3.293|4.352/5.636/6.717|—|
|battle on-2|3|1170|0|.050/.061/.086|2.733/4.216/4.584|1.314/1.706/1.855|2.948/3.267/3.287|4.276/5.408/5.976|-0.003|
|battle off-yuna|0|1166|0|.000/.001/.001|2.506/3.974/4.511|1.366/1.730/1.989|2.930/3.260/3.307|4.292/5.400/5.925|—|
|battle on-yuna|1|1175|0|.025/.030/.036|2.709/4.199/4.562|1.299/1.690/1.787|2.917/3.265/3.295|4.256/5.369/5.746|-0.013|
|battle off-rikku|0|1196|0|.000/.001/.001|2.464/3.869/4.410|1.347/1.699/1.835|2.876/3.276/3.303|4.183/5.351/5.820|—|
|battle on-rikku|1|1167|0|.026/.032/.038|2.564/4.090/4.580|1.361/1.689/1.880|2.925/3.269/3.301|4.285/5.341/5.746|+0.049|
|battle off-kimahri|0|1193|0|.000/.001/.001|2.527/4.063/4.624|1.341/1.686/1.780|2.883/3.246/3.276|4.195/5.330/5.710|—|
|battle on-kimahri|1|1188|0|.024/.031/.037|2.525/3.901/4.375|1.346/1.696/1.796|2.894/3.251/3.274|4.210/5.294/5.690|+0.011|

Compile OK; Hair/Pose/Cloth/HdFaces/ModelDetail 220/220 after merge. Linux build 0 errors; sweep 7/15/27 exact map/update 3/3, mean RGB differences 9.263/6.891/6.681 of 255. Player checks precede unrelated walker merge.

**Cloth follow-up:** Yuna skirt and Kimahri waist pins match body positions and dominant joints (46/46 and 40/40 HD); no shared hair-driver cause. Investigate retarget/fallback and picker leg influences separately. Neither garment changed.

**Owner check:** devsave 52, kami01, Remastered HD, free camera behind/above. Watch Yuna’s crown turning, Rikku’s braid bases and Kimahri’s mane. In battle `34,0,0` party `01060300020405ff`, check Rikku’s fringe against her forehead. Toggle Classic.
