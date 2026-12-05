# Falling water (lane R10)

FFXU's own falling water for the Remastered look: flowing water with foam, mist and spray where it lands, smooth at
every game speed and frame rate. Classic keeps the game's falls exactly as they are. Nothing here reads the game's
files: the new look is computed (noise, sines, hashes) and drawn on shapes taken from where the game draws its falls.

Status: survey done (step 1); three styles go to the owner in a choice gallery (step 2) before the look is built.

## What the game's falling water is made of

The probe (`--falling-water-probe=DIR`, below) was run on the rooms the developer saves reach, and on the two Besaid
falls rooms (`bsil05` on foot from developer save 11; the Valefor and Garuda battle, `bsil05_a`, from developer
save 7 with `--battle=8,0,4`). It logs every effect id with its box, every scrolling map material with its
upright share, and frames each candidate for a picture.

| Place | Map | Made of | Developer save |
| --- | --- | --- | --- |
| Besaid falls, field | `bsil05` | map effects: three tall sheets (`fp0`, `fp4`, `fp16`, 3 to 8 draws each, about 140-200 wide and 400 high), about 25 strips (one 256×128 texture) down the cliffs, eight splashes | 11, walk 20, 21/22, 22 |
| Besaid falls, battle | `bsil05_a` | map effects: two sheets (`fp0`, `fp1`, about 200 wide and 450 high), a thin fall (`fp8`), strips (`fp2`-`fp5`), spray (`fp6`) | 7, `--battle=8,0,4` |
| Macalania Woods, Lake Road | `mcfr04` | small map effects: a thin sheet down a trunk (`fp15`, 3 draws) | 55 |
| Mushroom Rock, valley | `kino01` | not falls: low mist sheets (`fp20`-`fp24`) | 39 |
| Kilika, Djose, Macalania lake, Gagazet, Calm Lands, Moonflow | `klyt01`, `djyt01`, `maca03`, `mtgz00`-`02`, `nagi00`/`01`, `kino02`/`05`/`07` | no falling water drawn in the rooms the saves start in | 17, 46, 60, 90-92, 82/86, 39-44 |

What the survey ruled out:
- **Map surfaces.** The game's scrolling map materials (its UV-animation and water shaders) in these rooms are skies,
  seas and pools: domes and rings 4,500 to 20,000 units across with upright rims, or flat water. No developer-save
  room has a fall built as map geometry. The rule keeps a size limit for that reason (below), so a dome can't count.
- **The texture.** The effects' texture names are video-memory slots (`13888_19_0_0_256_128`), the same slot holding
  different pictures in different rooms. A texture can't name a fall.
- Lane B43's always-1x list missed two of the field's strips (`bsil05-fp2`, `fp7`); this lane's list has them.

Pictures of each place: the lane's report (`.scratch/falling-water/`); none are committed.

## How FFXU finds falling water

`FallingWaterRules` (tested in EditMode):
- **By effect id**, one row per map, each marked as a sheet, a strip or a splash. Ids are stable (`level-fpN`, as
  `EffectOwners.IdAt` gives them), so the list holds across loads. An id goes on the list only once a picture shows
  it is a fall.
- **By material and shape**, for falls built as map geometry (none found yet): a material whose texture scrolls,
  whose area is at least 2,000 square units, at least 60% upright (faces within 45° of vertical), and no wider than
  3,000 units across (a fall is a few hundred; skies and seas are domes much wider).

## How the game's falls are hidden (Remastered only)

The plan for step 3, kept small: `EffectDrawView.Build` leaves out a listed draw when the falling-water look is on,
as it already does for lane R8's underwater overlay. The new look takes its shape and place from the same draws
(their positions, read before they are left out). Under the Classic look (`--look=classic`, the sweep) or with the
setting on Classic, nothing changes. Map surfaces would be hidden by their renderer, the same way.

The always-1x list (lane B43) keeps the game's falls on the wall clock above ×1 in Classic; the new look runs on its
own clock, smooth at every game speed, so it needs no list.

## The look (to be chosen in step 2)

Three styles go to the owner on the Besaid falls (field and battle), each beside Classic:
- **A, the game's water, smoothed:** the game's own sheets, scrolled smoothly at any speed, with soft foam and mist
  where they land.
- **B, a new water sheet:** FFXU's own shader on the falls' shape: flowing streaks, a refraction of what is behind,
  foam at the top and bottom, spray particles.
- **C, a cinematic fall:** B with drifting volumetric-looking mist, light shafts and wet rocks around it.

Cost targets (1920×1080, test-box's Radeon): A within 0.2 ms of GPU time, B within 0.5 ms, C within 1 ms, with the
main thread under 0.1 ms. The budget is a guide.

## Checks

```sh
tools/unity.sh test                                    # EditMode: FallingWaterRulesTests
# the survey's probe, a hidden run: effect ids, scrolling materials, a framed picture of each candidate
tools/test-box.sh (not published) --host local-box run --headless --timeout 300 -- --devsave=11 --language=en --assume-focus \
  --falling-water-probe=fw --falling-water-walk=20,21/22,22
tools/test-box.sh (not published) --host local-box run --headless --timeout 300 -- --devsave=7 --language=en --assume-focus \
  --falling-water-probe=fw --battle=8,0,4
```

`--falling-water-probe=DIR` writes `DIR/probe.txt` and `DIR/<room>-<n>-<what>.png`: the game's view, the listed
effects together, the listed sheets, each fall surface, and the `--falling-water-probe-top=N` (4) most upright
unlisted effects. `--falling-water-walk=MAP,...` walks there first (the room check's walker; `/` between
alternatives), `--battle=F,G,N` starts a battle and waits `--falling-water-battle-wait=S` (8) seconds. It frames
with `StateView3D.CloseUp` (a 30° view from the game camera's side) and exits 0.
