# Painted rooms rebuilt in 3D: results (lane R13 `rooms-3d`)

Numbers and names only. Rooms and their data: `docs/rooms-3d-census.md`; how it works:
`unity/FFXUnity/Assets/FFXU/Runtime/Rooms3D/README.md`. Pictures stay in `.scratch/rooms-3d/` (made from the game).

## Rebuilt against flat (step 2)

`--selftest-rooms-3d --hide-actors` on local-box, 1920×1080, Remastered, shadows and SSAO off, one held frame per room,
rebuilt then `RebuiltRoom.ForceFlat`. Differences per channel, 0-255.

- **78 / 78** rebuildable rooms rebuilt and drawn; the live camera matched the scene camera within 0.0001 units, 0°.
- Mean difference per room: median **0.0014**, average **0.064**, worst **1.76**; pixels over 32: median share 0.
- The six rooms over 0.25: `znkd12` 1.76, `bvyt03` 0.73, `sins00` 0.52, `znkd13` 0.38, `bsvr06` 0.29, `guad03` 0.26.
  Why: Remastered effects that read depth (water, screen-space reflections, glow) now see the planes' and the
  floor's real depth instead of the flat pass's far depth, so water and reflections on the floor change. The
  painting itself is the same pixels.
- With characters shown (`kami01` 0.72, `luca04` 0.29), the difference is the characters' shadows falling on
  the 3D floor: the intended gain.

## Shadows, SSAO and water (step 3)

`--rooms-3d-look` (shadows High + SSAO), rebuilt against flat, mean / pixels over 8:
`kami01` 0.95 / 2.6 %, `ptkl14` 0.76 / 3.7 %, `luca04` 0.47 / 2.1 %, `slik04` 0.16 / 0.6 %, `ikai01` 0.13 / 0.6 %.
Characters' shadows land on the floor and SSAO darkens contacts (counters, feet, plant pots); the flat room had
neither.

## Cost (test-box, `--exclusive`, `kami01`, 1861×1024, 20 s each, rebuilt / flat / rebuilt / flat)

| | main work mean / p95 / p99 (ms) | render | GPU |
|-|-|-|-|
| flat | 2.63 / 3.01 / 3.34-3.40 | 0.69-0.72 / 0.91-0.92 / 0.96 | 1.88 / 1.91 / 1.92 |
| rebuilt | 3.07-3.10 / 3.50-3.51 / 3.81-3.82 | 0.71-0.72 / 0.91 / 0.96-1.08 | 2.30-2.31 / 2.93 / 2.95 |

About +0.45 ms main and +0.42 ms GPU (mean); the GPU part is the opaque planes and the floor in the depth prepass,
which shadows, SSAO and water then use. Render thread flat.

Build: median 0.55 ms in one frame; with floors inside the 1 ms step (cfa2dde2) `lchb12` 7.0 → 0.8 ms,
`bsvr04` 8.3 → 0.3, `kami01` 9.4 → 1.1. The first room of a run still pays the shader load (`genk04` 5.7 ms in its
longest step). Longest load frame, rebuilt / `--no-rooms-3d`: `genk04` 27.5 / 29.4, `lchb12` 30.3 / 43.2,
`bsvr04` 23.8 / 15.9, `kami01` 42.9 / 61.0 ms (run-to-run noise; no hitch added).

## Depth and a free camera (step 4)

`.scratch/rooms-3d/py/depth.py` over 120 room scenes: how far the eye may move before a layer's foot slides on the
floor, or a gap opens behind a nearer layer, by more than 2 PS2 pixels (about 5 pixels at 1080p).

- Translation radius: median **0.21** world units (p10 0.07, p90 0.66), about 0.5 % of the eye's depth to the
  floor. Rotation about the eye is exact (planes have no parallax from their own eye).
- Placing each layer on the walk mesh at its foot instead of at the game's z: better in 7 scenes, worse in 16.
  No gain: the layers' depths are the painter's, not the floor's.
- Proposal: a free camera in rebuilt rooms is rotation (look around, zoom) plus at most ~0.2 units of
  translation (a sway or a lean). Walking the camera needs layers split and filled (inpainted) behind, or authored
  meshes through the dressing hook.

## Actors in front of painted props (lane B437 `npc-over-2d`)

Owner report: in `genk06` (map 235) an NPC behind the stall's counter is drawn in front of it. That matches the game.
Each layer is drawn at view depth 10·z, and scene 0 paints the stall and pole into layer 1 (z 280, depth 2800), while
the NPC stands at depth 285. Only scene 1, the close-up, has the pole and counter as cut-outs (z 12, depth 120).
Tests in `MapLayersTests` pin this: `ALayerIsDrawnAtTenTimesItsZ`,
`Genk06TheStallsBackdropIsBehindTheNpcAndOnlyTheCloseUpsCutOutHidesHim` and `LayersDrawFarFirstAfterTheOpaqueWorld`.

How the census works: walk-mesh stand-ins are sampled at the feet and at +7.5 and +15 units, in all 78 rebuilt rooms.
A stand-in counts as "far-front" when the nearest opaque layer behind it is at least 2× its depth. It counts as
"covered" when another scene's cut-out plane (a layer nearer than that scene's farthest walk depth), placed at 10·z,
crosses the eye-to-actor ray on an opaque texel.

- 77 of 78 rooms have actors in front of a far painted backdrop (all except `klyt02`).
- 24 rooms have more than one scene. Hiding actors behind cut-outs taken from another camera (option B, waiting on
  the owner) would cover some actors in 20 of the 24: `hiku00` 62 %, `hiku20` 62 %, `hiku05` 55 %, `ikai01` 38 %,
  `znkd00` 28 %, `kami02` 19 %, `bvyt06` 15 %, `znkd12` 13 %, `hiku02` 11 %, `luca04` 11 %, `mtgz03`, `genk06`,
  `mcfr09` 3 %, and 1 % or less in `swin04`, `bvyt04`, `slik04`, `azit00`, `genk13`, `kami01` and `sins00`.
  `bvyt02`, `genk02`, `zkrn03` and `zkrn06` have no covered stand-ins.

## Checks

EditMode `Rooms3DTests` 10/10 (full suite 1984/1976/0/8 on the shared shader change); sweep `7 15 27` 3/3 exact;
devsave 52 (`kami01`) walks and talks (`--selftest-click-move` PASS). Devsave 14 (`ptkl14`) fails click-move stage 1
(`ControlLost`) with the rebuild on and with `--no-rooms-3d` alike: not this lane's.
