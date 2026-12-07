# The painted 2D rooms: census (lane R13 `rooms-3d`)

Numbers and names only, made by `tools/rooms-3d-census.py --out .scratch/rooms-3d/census` from the player's own game
files (`ffx-import maps`, `map2d`, `gamedata`; `ffx script disasm`). Everything the tool writes under `.scratch/` is
derived from the game and stays there; this table is regenerated with `--table`.

## Summary

- **129** levels in the map catalogue have a 2D model (`.../2d/mdl/d3d11/<map>.dae.phyre`); **105** of them have
  layers (24 are empty 2D models: `bsil01`, `grid00`, `sins02`...).
- **78** levels (**806** layers, **79** map numbers) are **rebuilt**: every 2D scene of theirs has its fixed camera in
  the map file (`YNSC` camera block: eye, target, up, field of view). 50 of them have no 3D model at all (the "2D
  rooms" proper); 28 have both (painted backdrops behind 3D parts: `slik04`, `luca04`, `hiku00`...).
- **27** levels have layers but no scene camera (`overlay`): their layers (mostly at z 0.01-0.06, or full-screen
  title/blitzball pictures) are screen overlays over a 3D room drawn by the game's moving camera (`kami00`, `bika01`,
  `titl00`, `bltz02`...). They keep the flat layer pass: a rebuild has no fixed camera to project from.
- **24** rebuilt levels have more than one 2D scene (2 to 5). Each scene has its own camera, and its own walk-mesh page
  (scene `n` is page `n`: the counts match on all 24). The scene is chosen at entry (the entrance's page) or by
  `SetMapIdPage` (`0x0189`, two calls in the whole game), both through `yiSetPreBgPage` → `Yn_PreBgChangeStage`;
  the snapshot's `Layers.Scene` follows it.
- **5** rebuilt levels show or hide single layers from their scripts (`MapPartShow` `0x800f` / `MapPartHide`
  `0x8010`: `kami01`, `hiku00`, `hiku20`, `azit00`, `znkd00`); the snapshot's `Layers.Entries` follows them.
- Layer depth (the mesh's z; the game draws a layer at 10 z view units): 0.99 to 786, the farthest layer at 100 on most
  rooms. Fields of view (the block's, horizontal over 4:3): 25.2° to 82.3°.

Columns: **Rebuilt** (yes / overlay), **3D model** (the level has a 3D map model too), **Scenes**, **Layers**, **Depth**
(min..max layer z), **Cameras** (scene camera blocks that set a camera), **FOV** (their fields of view, degrees),
**Maps** (map numbers of the level's events), **Walk tris** and **Walk area** (the start page of the walk mesh,
field units²; a few levels carry the 1000-unit placeholder quad), **Scene calls** (`SetMapIdPage` calls in the
scripts), **Layer switches** (`MapPartShow`/`Hide` calls; on overlay levels these switch 3D map parts, not layers).

## The rooms

| Level | Rebuilt | 3D model | Scenes | Layers | Depth (z) | Cameras | FOV | Maps | Walk tris | Walk area | Scene calls | Layer switches |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| `azit00` | yes | yes | 3 | 11 | 9.0..120.0 | 3 | 63.741 | 276 | 50 | 9946.7 | 0 | 12 |
| `azit05` | yes | no | 1 | 3 | 7.0..200.0 | 1 | 46.873 | 303 | 40 | 1706.6 | 0 | 0 |
| `azit06` | yes | no | 1 | 5 | 1.0..100.0 | 1 | 63.741 | 286 | 17 | 800.5 | 0 | 0 |
| `azit07` | yes | no | 1 | 4 | 1.0..99.0 | 1 | 63.741 | 275 | 25 | 836 | 0 | 0 |
| `bika01` | overlay | yes | 1 | 10 | 0.01..0.05 | 0 | - | 136 | 3185 | 656490 | 0 | 30 |
| `bjyt05` | overlay | yes | 1 | 1 | 0.01..0.01 | 0 | - | 51 | 291 | 118330 | 0 | 0 |
| `bltz02` | overlay | no | 1 | 28 | 80.0..100.0 | 0 | - | 212,347 | 104 | 73486.7 | 0 | 800 |
| `bsil00` | overlay | yes | 1 | 1 | 0.01..0.01 | 0 | - | 70,252 | 839 | 552442 | 0 | 1 |
| `bsvr04` | yes | no | 1 | 3 | 1.5..100.0 | 1 | 43.6 | 142 | 28 | 1322.6 | 0 | 0 |
| `bsvr05` | yes | no | 1 | 11 | 1.0..93.0 | 1 | 43.6 | 143 | 36 | 1290 | 0 | 0 |
| `bsvr06` | yes | no | 1 | 4 | 3.0..99.98 | 1 | 49.2 | 144 | 18 | 1091.5 | 0 | 0 |
| `bsvr09` | yes | no | 1 | 7 | 3.0..100.0 | 1 | 43.602 | 145 | 55 | 1317 | 0 | 0 |
| `bsyt03` | yes | no | 1 | 6 | 2.0..100.0 | 1 | 40.757 | 146 | 115 | 2252.8 | 0 | 0 |
| `bsyt04` | yes | no | 1 | 9 | 4.0..100.0 | 1 | 40.757 | 147 | 140 | 1992.6 | 0 | 0 |
| `bvyt01` | yes | no | 1 | 14 | 15.0..250.0 | 1 | 40.767 | 305 | 19 | 2921.5 | 0 | 0 |
| `bvyt02` | yes | no | 2 | 11 | 3.0..400.0 | 2 | 37.238/54.432 | 180 | 376 | 11964.5 | 0 | 0 |
| `bvyt03` | yes | no | 1 | 14 | 7.0..375.0 | 1 | 29.466 | 181 | 34 | 1817 | 0 | 0 |
| `bvyt04` | yes | no | 2 | 14 | 7.0..530.0 | 2 | 37.238/45.02 | 182 | 183 | 10994.5 | 0 | 0 |
| `bvyt06` | yes | no | 3 | 16 | 4.0..786.0 | 3 | 40.767 | 287 | 51 | 5136.1 | 0 | 0 |
| `djyt02` | yes | no | 1 | 9 | 5.0..100.0 | 1 | 40.767 | 210 | 107 | 1455.2 | 0 | 0 |
| `djyt04` | yes | no | 1 | 6 | 3.18..100.0 | 1 | 63.741 | 160 | 98 | 4118 | 0 | 0 |
| `djyt05` | yes | no | 1 | 6 | 3.0..265.0 | 1 | 63.741 | 161 | 93 | 4043.8 | 0 | 0 |
| `dome02` | overlay | yes | 1 | 4 | 21.0..240.0 | 0 | - | 317 | 509 | 229039 | 0 | 0 |
| `genk02` | yes | yes | 2 | 4 | 17.0..99.0 | 2 | 41/62 | 234 | 16 | 84962.3 | 0 | 0 |
| `genk04` | yes | yes | 1 | 3 | 30.0..250.0 | 1 | 55 | 187 | 62 | 3594.6 | 0 | 0 |
| `genk05` | yes | yes | 1 | 6 | 24.0..454.0 | 1 | 60 | 188 | 197 | 40737.8 | 0 | 0 |
| `genk06` | yes | yes | 2 | 10 | 9.75..580.0 | 2 | 35/45 | 235 | 187 | 27422.3 | 0 | 0 |
| `genk10` | overlay | yes | 1 | 8 | 0.017..0.06 | 0 | - | 291 | 2 | 39997.2 | 0 | 35 |
| `genk11` | yes | yes | 1 | 2 | 11.0..100.0 | 1 | 40.767 | 189 | 73 | 3395 | 0 | 0 |
| `genk12` | yes | yes | 1 | 9 | 12.0..100.0 | 1 | 50 | 190 | 353 | 33047 | 0 | 0 |
| `genk13` | yes | yes | 2 | 8 | 7.0..100.0 | 2 | 45/50 | 236 | 193 | 17938 | 0 | 0 |
| `genk16` | overlay | yes | 1 | 5 | -0.97..0.05 | 0 | - | 97 | 426 | 104622 | 0 | 15 |
| `guad01` | yes | no | 1 | 15 | 4.0..100.0 | 1 | 39.319 | 243 | 65 | 1152.6 | 0 | 0 |
| `guad02` | yes | no | 1 | 12 | 5.0..100.0 | 1 | 49.32 | 172 | 89 | 658.5 | 0 | 0 |
| `guad03` | yes | no | 1 | 13 | 4.507..100.0 | 1 | 36.777 | 173 | 69 | 973.3 | 0 | 0 |
| `guad04` | yes | no | 1 | 12 | 3.2..99.0 | 1 | 48.086 | 174 | 70 | 1544.9 | 0 | 0 |
| `hiku00` | yes | yes | 4 | 29 | 3.8..570.0 | 4 | 63.729/63.742/75.178 | 211 | 232 | 23043.9 | 0 | 4 |
| `hiku02` | yes | no | 3 | 15 | 6.634..100.0 | 3 | 63.741 | 351 | 488 | 9588 | 0 | 0 |
| `hiku05` | yes | no | 4 | 20 | 2.0..100.0 | 4 | 63.741 | 265 | 367 | 14452.3 | 0 | 0 |
| `hiku20` | yes | yes | 4 | 27 | 3.8..570.0 | 4 | 63.729/63.742/75.178 | 375 | 232 | 23043.9 | 0 | 5 |
| `hiku21` | overlay | yes | 1 | 48 | 0.01..1.583 | 0 | - | 382 | 2945 | 6460.4 | 0 | 81 |
| `ikai00` | yes | no | 1 | 13 | 7.0..100.0 | 1 | 41.823 | 175 | 189 | 51528.9 | 0 | 0 |
| `ikai01` | yes | no | 5 | 31 | 1.0..465.0 | 5 | 40.19/43.09/46.873/49.826/51.8 | 257,364 | 145 | 12798.6 | 0 | 0 |
| `kami00` | overlay | yes | 1 | 6 | 0.01..0.06 | 0 | - | 140 | 4948 | 680704 | 0 | 18 |
| `kami01` | yes | no | 2 | 22 | 10.0..100.0 | 2 | 43.52 | 263 | 118 | 2620.3 | 0 | 2 |
| `kami02` | yes | yes | 3 | 18 | 2.0..100.0 | 3 | 47.514/59.017 | 264 | 28 | 1330.6 | 0 | 0 |
| `kami04` | yes | yes | 1 | 8 | 6.2..222.0 | 1 | 40.767 | 256 | 81 | 16738.7 | 0 | 0 |
| `kino00` | overlay | yes | 1 | 6 | 0.01..0.05 | 0 | - | 79 | 2909 | 357297 | 0 | 18 |
| `kino04` | overlay | yes | 1 | 6 | 0.01..0.05 | 0 | - | 93 | 1010 | 500960 | 0 | 38 |
| `klyt02` | yes | no | 1 | 3 | 34.0..99.0 | 1 | 60.635 | 166 | 912 | 62563.7 | 0 | 0 |
| `klyt06` | yes | no | 1 | 7 | 1.0..100.0 | 1 | 54.432 | 155 | 123 | 2505.9 | 0 | 0 |
| `klyt07` | yes | no | 1 | 7 | 1.0..100.0 | 1 | 54.432 | 156 | 99 | 2345 | 0 | 0 |
| `lchb09` | yes | yes | 1 | 8 | 8.0..98.0 | 1 | 32.905 | 157 | 10 | 12483.9 | 0 | 0 |
| `lchb10` | yes | yes | 1 | 4 | 8.0..100.0 | 1 | 69.53 | 170 | 105 | 9075.4 | 0 | 0 |
| `lchb11` | yes | no | 1 | 5 | 10.0..99.0 | 1 | 72.5 | 158 | 143 | 9038.6 | 0 | 0 |
| `lchb12` | yes | yes | 1 | 19 | 3.0..100.0 | 1 | 75.158 | 184 | 646 | 229794 | 0 | 0 |
| `luca04` | yes | yes | 3 | 40 | 2.0..100.0 | 3 | 57.822 | 159 | 212 | 10896.1 | 0 | 0 |
| `luca06` | overlay | yes | 1 | 8 | 0.01..97.0 | 0 | - | 107,391 | 356 | 29515.4 | 0 | 39 |
| `luca08` | yes | yes | 1 | 10 | 3.14..100.0 | 1 | 57.822 | 377 | 352 | 15389.6 | 0 | 0 |
| `maca01` | yes | no | 1 | 7 | 7.0..100.0 | 1 | 43.52 | 215 | 179 | 3819.9 | 0 | 0 |
| `mcfr00` | overlay | yes | 1 | 6 | 0.01..0.05 | 0 | - | 110 | 370 | 57692 | 0 | 19 |
| `mcfr05` | yes | no | 1 | 3 | 5.0..100.0 | 1 | 25.218 | 176 | 191 | 25329.2 | 0 | 0 |
| `mcfr06` | yes | no | 1 | 3 | 5.0..100.0 | 1 | 25.218 | 273 | 191 | 25329.2 | 0 | 0 |
| `mcfr07` | yes | no | 1 | 3 | 12.0..100.0 | 1 | 32.046 | 177 | 203 | 10683.6 | 0 | 0 |
| `mcfr08` | yes | no | 1 | 3 | 12.0..100.0 | 1 | 32.046 | 274 | 203 | 10683.6 | 0 | 0 |
| `mcfr09` | yes | no | 2 | 5 | 5.0..100.0 | 2 | 32.007/36.922 | 238 | 193 | 8695.1 | 0 | 0 |
| `mcfr11` | yes | no | 1 | 2 | 2.54..100.0 | 1 | 61.488 | 183 | 33 | 1770.1 | 0 | 0 |
| `mcfr14` | overlay | yes | 1 | 6 | 0.01..0.06 | 0 | - | 329 | 103 | 40194.4 | 0 | 19 |
| `mcyt03` | yes | no | 1 | 6 | 6.99..105.0 | 1 | 50 | 178 | 103 | 4892.4 | 0 | 0 |
| `mcyt04` | yes | no | 1 | 7 | 7.0..105.0 | 1 | 50 | 179 | 113 | 4536.7 | 0 | 0 |
| `mihn03` | yes | no | 1 | 5 | 4.0..100.0 | 1 | 45.603 | 171 | 114 | 3730.3 | 0 | 0 |
| `mmmc00` | overlay | no | 2 | 2 | 100.0..100.0 | 0 | - | 240 | 1250 | 6.25e+06 | 0 | 0 |
| `mtgz00` | overlay | yes | 1 | 6 | 0.01..0.06 | 0 | - | 259 | 2466 | 101017 | 0 | 19 |
| `mtgz03` | yes | yes | 3 | 17 | 8.0..440.0 | 3 | 51.77/66.595/66.808 | 309 | 225 | 31993.4 | 0 | 0 |
| `nagi07` | yes | no | 1 | 4 | 5.09..100.0 | 1 | 69.557 | 307 | 82 | 2087.5 | 0 | 0 |
| `ptkl00` | overlay | yes | 1 | 6 | 0.02..97.0 | 0 | - | 139 | 200 | 9.99936e+07 | 0 | 16 |
| `ptkl08` | yes | no | 1 | 6 | 5.0..100.0 | 1 | 45.969 | 151 | 68 | 409.9 | 0 | 0 |
| `ptkl14` | yes | no | 1 | 5 | 4.0..210.0 | 1 | 45.969 | 152 | 50 | 1897.8 | 0 | 0 |
| `ptkl17` | yes | no | 1 | 11 | 4.654..351.0 | 1 | 51.049 | 293 | 54 | 493.2 | 0 | 0 |
| `ptkl18` | yes | no | 1 | 9 | 4.65..314.0 | 1 | 51.049 | 294 | 54 | 493.2 | 0 | 0 |
| `sins00` | yes | no | 2 | 19 | 20.0..450.0 | 2 | 60/82.28 | 322 | 17 | 81807.2 | 0 | 0 |
| `slik00` | overlay | yes | 1 | 8 | 0.02..100.0 | 0 | - | 301 | 752 | 39727.8 | 0 | 26 |
| `slik03` | yes | yes | 1 | 5 | 4.85..98.0 | 1 | 63.742 | 154 | 94 | 1716 | 0 | 0 |
| `slik04` | yes | yes | 3 | 25 | 0.99..100.99 | 3 | 33.577/52.628/52.994 | 148 | 102 | 9634.4 | 0 | 0 |
| `slik07` | yes | yes | 1 | 9 | 4.45..306.0 | 1 | 60.562 | 149 | 70 | 3474.7 | 0 | 0 |
| `slik08` | yes | yes | 1 | 8 | 4.0..100.0 | 1 | 63.741 | 150 | 35 | 2371.9 | 0 | 0 |
| `swin00` | overlay | yes | 1 | 6 | 0.01..0.06 | 0 | - | 302 | 718 | 39704.8 | 0 | 24 |
| `swin02` | overlay | yes | 1 | 7 | 0.01..97.0 | 0 | - | 94 | 708 | 39756.5 | 0 | 20 |
| `swin03` | yes | yes | 1 | 5 | 5.0..98.0 | 1 | 63.742 | 185 | 94 | 1716 | 0 | 0 |
| `swin04` | yes | yes | 3 | 25 | 0.99..519.0 | 3 | 33.577/52.628/52.994 | 237 | 102 | 9634.4 | 0 | 0 |
| `swin07` | yes | yes | 1 | 8 | 4.5..100.0 | 1 | 60.562 | 167 | 74 | 3810.4 | 0 | 0 |
| `swin08` | yes | yes | 1 | 8 | 5.0..100.0 | 1 | 63.741 | 168 | 47 | 2371.9 | 0 | 0 |
| `swin09` | yes | yes | 1 | 6 | 5.0..172.0 | 1 | 63.742 | 169 | 94 | 1716 | 0 | 0 |
| `titl00` | overlay | no | 1 | 14 | 87.0..99.0 | 0 | - | 23 | 1250 | 6.25e+06 | 0 | 6 |
| `titl01` | overlay | no | 1 | 9 | 92.0..100.0 | 0 | - | 292 | 0 | 0 | 0 | 2 |
| `titl02` | overlay | no | 1 | 8 | 93.0..100.0 | 0 | - | 348 | 1250 | 6.25e+06 | 0 | 15 |
| `zkrn03` | yes | yes | 2 | 17 | 8.1..500.0 | 2 | 54.699/60.51 | 314 | 30 | 26670.4 | 0 | 0 |
| `zkrn06` | yes | no | 2 | 3 | 99.0..100.0 | 2 | 40.81/68.781 | 315 | 151 | 6443.6 | 0 | 0 |
| `znkd00` | yes | no | 3 | 14 | 10.0..459.0 | 3 | 40.19/40.767/50 | 297 | 51 | 48840.2 | 0 | 2 |
| `znkd03` | overlay | yes | 1 | 1 | 0.01..0.01 | 0 | - | 249 | 596 | 64048.2 | 0 | 1 |
| `znkd04` | overlay | yes | 1 | 1 | 0.01..0.01 | 0 | - | 191 | 596 | 64048.2 | 0 | 3 |
| `znkd05` | overlay | yes | 1 | 1 | 0.01..0.01 | 0 | - | 165 | 297 | 10152.7 | 0 | 2 |
| `znkd07` | overlay | yes | 1 | 1 | 0.01..0.01 | 0 | - | 134 | 596 | 64098.2 | 0 | 3 |
| `znkd12` | yes | no | 2 | 19 | 5.6..210.0 | 2 | 46.873/53.147 | 370 | 71 | 35806.5 | 0 | 0 |
| `znkd13` | yes | no | 1 | 6 | 37.0..460.0 | 1 | 50 | 371 | 73 | 45975.4 | 0 | 0 |
