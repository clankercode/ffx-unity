# Falling water (lane R10)

The game's own falling water, smoothed, in the Remastered look (the owner's pick of three, 2026-12-06: "the game's
water, smoothed"; a proper water remaster is a later lane). The game moves its falls by redrawing them every update,
so at 30 Hz they step, swap UV states and flash, worst above 1×. FFXU keeps their shapes still and moves the game's
own texture down them on a smooth clock, plays the flipbook strips and splashes as a steady blend of their frames, and
adds soft foam and mist where the sheets land. Classic keeps the game's falls exactly as they are. Nothing here reads
the game's files: the look samples only the texture the game's own draws are given.

**Settings › Graphics › Falling water:** Remastered (the default) or Classic. Read every frame: a change shows on the
next frame. Under the Classic look (F7, or `--look=classic`) the game's falls draw as before, whatever the row says.
Command line: `--falling-water=classic|remastered` for the run.

## What the game's falling water is made of

The probe (`--falling-water-probe=DIR`, below) was run on the rooms the developer saves reach, and on the two Besaid
falls rooms (`bsil05` on foot from developer save 11; the Valefor and Garuda battle, `bsil05_a`, from developer
save 7 with `--battle=8,0,4`). It logs every effect id with its box, every scrolling map material with its
upright share, and frames each candidate for a picture.

| Place | Map | Made of | Developer save |
| --- | --- | --- | --- |
| Besaid falls, field | `bsil05` | map effects: three tall sheets (`fp0`, `fp4`, `fp16`, 3 to 8 draws each, about 140-200 wide and 400 high), 27 strips (one 256×128 texture) down the cliffs, eight splashes | 11, walk 20, 21/22, 22 |
| Besaid falls, battle | `bsil05_a` | map effects: two sheets (`fp0`, `fp1`, about 200 wide and 450 high), a thin fall (`fp8`), strips (`fp2`-`fp5`), spray (`fp6`) | 7, `--battle=8,0,4` |
| Macalania Woods, Lake Road | `mcfr04` | not falls: a vertical light/mist shaft beside a trunk (`fp15`, 3 draws) | 55 |
| Mushroom Rock, valley | `kino01` | not falls: low mist sheets (`fp20`-`fp26`) | 39 |
| Kilika, Djose, Macalania lake, Gagazet, Calm Lands, Moonflow | `klyt01`, `djyt01`, `maca03`, `mtgz00`-`02`, `nagi00`/`01`, `kino02`/`05`/`07` | no falling water drawn in the rooms the saves start in | 17, 46, 60, 90-92, 82/86, 39-44 |

What the survey ruled out:
- **Map surfaces.** The game's scrolling map materials (its UV-animation and water shaders) in these rooms are skies,
  seas and pools: domes and rings 4,500 to 20,000 units across with upright rims, or flat water. No developer-save
  room has a fall built as map geometry. The rule keeps a size limit for that reason (below), so a dome can't count.
- **The texture.** The effects' texture names are video-memory slots (`13888_19_0_0_256_128`), the same slot holding
  different pictures in different rooms. A texture can't name a fall.
- Lane B43's always-1x list missed one of the field's sheets (`bsil05-fp0`) and two strips (`bsil05-fp2`, `fp7`); this lane's list has them.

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

`EffectDrawView.Build` leaves out a listed draw while the look is on (`FallingWaterRuntime.Hides`), as it already
does for lane R8's underwater overlay, and hands it to `FallingWaterShapes` first; the always-1x mix skips the same
ids so nothing is drawn twice. It rebuilds the capture shown when `Hides` flips, so the setting and F7 show on the
next frame, a paused game too. A run pinned Classic (`--look=classic`, the sweep) never makes the runtime: nothing
changes. Map surfaces would be hidden by their renderer, the same way.

## The shapes (`FallingWaterShapes`)

The game redraws each fall every update: sheets scroll their UVs, strips are flipbook quads, the battle's second
sheet fades in by drawing 6 triangles and then 58, and the field's long thin stream fades a band of strength down its
vertices' colours. The look keeps one still shape per draw slot (`bsil05-fp0#2`: the effect id and the draw's place
among that effect's draws):
- the fullest capture so far (more sound triangles; as many, with a stronger mean alpha, takes over too);
- each vertex at the strongest colour it has had (a draw laid out the same), so the whole fall shows and holds;
- the game's UV scroll, measured as the median wrapped step against the capture two updates back;
- strips and splashes are flipbooks (a frame each update, some updates none): their last 8 captures are kept as a loop
  and drawn together, each at an eighth, which for the game's added light is its mean picture, steady, not stepping.
A shape the game stops drawing for 20 updates goes. Rebuilds happen only when a shape changes, which settles within
a cycle of the game's animation.

`FallingWaterRuntime` groups the slots by effect (one frame each: top, bottom, height, the across axis) and draws in
one pass just after the game's Main effects (`AfterRenderingTransparents + 1`): Besaid's sky and sea are effects
too, and drawing before them hid the falls behind them. Every moving term runs on the water's clock (the game's clock
between updates at 1×, or the normal rate above 1× with always-1x on), so nothing steps at 30 Hz and it holds still
when paused, held or loading a room.

## The look

Shader `FFXU/Look/FallingWater` (`Resources/FfxuFallingWater.shader`), drawn in one pass just after the game's Main
effects (`AfterRenderingTransparents + 1`), depth-tested against the scene:
- **Pass 0, the falls:** the game's texture on each sheet, at the game's own scroll speed (measured) or, where
  that can't be read, moved down the fall at 200 units a second; strips never scroll (their UVs pick a sprite on an
  atlas: scrolled, they slide into other sprites, lane B142), and they and clamped sheets hold their picture while a
  soft shimmer runs down them; flipbook frames each at an eighth (the shader scales its whole output, as an added draw
  ignores alpha; a silent update keeps an empty frame); the game's blend (by alpha, added by alpha, added) as one
  premultiplied blend; soft foam over the lowest part of a sheet (not strips: they often end mid-cliff).
- **Pass 1, mist and foam:** 5 mist puffs and 6 foam puffs where each sheet lands (camera-facing quads that rise,
  spread and fade on the clock). Strips and splashes get none: a strip often ends on a ledge mid-cliff.

**The clock.** At 1× the water runs on the game's clock between updates (`EffectClock`). Above 1× with the always-1x
setting on (Settings › Game, the default) it runs at the normal rate, as the game's own listed falls do (lane B43),
so a fast game doesn't race the water; with it off it follows the game speed. It holds still while the game is
paused, held, under the Esc menu or loading a room.

**Cost** (test-box, 1920×1080, Vulkan, `--exclusive`, Besaid's field falls, on against off, 2 × 8 s each): GPU +0.20 ms
mean (+0.65 ms p95), main-thread work +0.05 ms mean (+0.28 ms p95), render thread unchanged (0.00 / −0.03 ms). The
budget (a guide) was 0.2 ms of GPU time and under 0.1 ms of main-thread work.

## Checks

```sh
tools/unity.sh test   # EditMode: FallingWaterRulesTests, FallingWaterShapesTests (the rule, the setting, the clock)
# the look live: switch (setting and F7), held, x1/x2/x4; pictures, 60 fps clips and the cost
FFX_NO_STEAM=1 tools/test-box.sh (not published) run --exclusive --size 1920x1080 --timeout 300 -- -screen-width 1920 \
  -screen-height 1080 -screen-fullscreen 1 --mute --language=en --assume-focus --devsave=11 \
  --falling-water-walk=20,21/22,22 --selftest-falling-water --falling-water-shots=fw --falling-water-zoom=.6 \
  --falling-water-clip=6 --falling-water-cost=8
# the battle: --devsave=7 --battle=8,0,4 instead of the walk
```

`--selftest-falling-water` (dev builds) reaches the falls (`--falling-water-walk=MAP,...`, the room check's walker,
`/` between alternatives; `--battle=F,G,N`, then `--falling-water-battle-wait=S`, 8), then checks that Remastered
keeps shapes, leaves the game's falls out and draws; that the setting on Classic and F7's Classic each bring the
game's falls back the next frame; that the water holds still while the game is held; and that at ×1, ×2 and ×4 it
moves at about the normal rate, never stepping back or jumping more than 0.25 s in a frame. `--falling-water-shots=DIR` frames the falls
(`--falling-water-zoom=Z`, `--falling-water-view=all` for strips and splashes too, or a fixed world pose
`--falling-water-cam=FX,FY,FZ,AX,AY,AZ`) with FFXU's UI hidden and keeps
`DIR/classic.png`, `DIR/remastered.png`; `--falling-water-clip=S` adds S seconds of 60 fps frames (half size) of each
look at each speed, `DIR/<look>-x<speed>/0000.jpg` (`ffmpeg -framerate 60`); `--falling-water-cost=S` measures S
seconds each of off, on, off, on at 1×, uncapped: the main thread's work minus its waits, the render thread and the
GPU (mean, p95, p99), with the frame gap beside them (`ffx falling-water cost:` lines, `DIR/cost.txt`).
`--falling-water-only=ID,..` draws only those effects' falls. Each step fails after 5 s without progress.

`--falling-water-probe=DIR` writes `DIR/probe.txt` and `DIR/<room>-<n>-<what>.png`: the game's view, the listed
effects together, the listed sheets, each fall surface, and the `--falling-water-probe-top=N` (4) most upright
unlisted effects. `--falling-water-walk=MAP,...` walks there first (the room check's walker; `/` between
alternatives), `--battle=F,G,N` starts a battle and waits `--falling-water-battle-wait=S` (8) seconds. It frames
with `StateView3D.CloseUp` (a 30° view from the game camera's side) and exits 0.

Lane B296 added these to the probe:
- `--falling-water-warp=MAP[,ENTRANCE]` jumps to a room first. MAP is a map number or a room code (`bvyt10`, looked
  up in the room graph; the log says `ffx falling water: warp X is map N`). Use it from a developer save beside the
  room: devsave 102 for bvyt10 (195), devsave 109 for bvyt00 (205).
- `--falling-water-probe-ids=ID,...` names the effects to trace and frame, listed or not; `bvyt10-fp*` takes a prefix.
- `--falling-water-probe-trace=N` writes N updates of per-draw sums (vertices, held, colour, UV) to `probe.txt`, then
  a census per effect: `census ID: seen N updates, held N draws, drawn whole by the pair rule N`, and a
  `census total:` line. With `--falling-water-probe-ids='*'` it covers every effect in the room.
- `--falling-water-probe-dump=ID` writes that effect's every vertex per traced update to `DIR/dump.txt`: colour, UV,
  point, and whether an index uses it.
- `--falling-water-probe-clip=S` keeps S seconds of 60 fps frames, framed on the traced effects (the game's camera with
  `--falling-water-probe-view=game`). It runs at each speed of `--falling-water-probe-speeds=1,2` and in each look of
  `--falling-water-probe-looks=remastered,classic`, into `DIR/<look>-x<speed>/0000.jpg`. The recorder is
  `FallingWaterClip`.

These found the bvyt00/bvyt10 fall-foot flashing (B296). It was not the falls. It was `GrowthHold` holding the splash
sprite batches' cross-fade growth; see `Runtime/Effects/README.md`.
