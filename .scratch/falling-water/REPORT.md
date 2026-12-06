ready 438d5c1d

# R10 falling-water: the game's falls, smoothed

**The owner's pick** (gallery 2026-12-06 00:54, `answers-20261206-005419.json`): **A, "the game's water, smoothed"**,
with the note: "We can fix fix it at least, but we still do want to remaster the water *properly*. I was not
impressed by B or C, and C had rendering artifacts still even". So this lane lands A; B and C are cut (their code is
in the history at `b4ba3df`), and a proper remaster is written up below for a later lane.

## What was built

- **The survey** (step 1, `2dc30b2`): only Besaid's falls are falls in the rooms the developer saves reach, all of
  them map effects, listed by id (`FallingWaterRules`): field `bsil05` (3 sheets, ~25 strips, 8 splashes) and battle
  `bsil05_a` (2 sheets, a thin fall, strips, spray). Map surfaces with scrolling textures are skies and seas only.
  Table in `Runtime/Look/FallingWater/README.md`.
- **The look (A)**: the game's own fall draws are left out in Remastered and drawn instead from still shapes
  (`FallingWaterShapes`) with the texture the game gave them: the UV scroll moves smoothly on the water's clock (no
  30 Hz steps, no swapped UV states, no flashing), flipbook strips and splashes are a steady blend of their last 8
  frames, soft foam over the lowest fifth, and 5 mist + 6 foam puffs where each sheet lands.
- **The water's clock**: the game's clock between updates at ×1; above ×1 with Always 1× on (the default) the normal
  rate on wall seconds while the game hands over updates (held 0.1 s after the last); still when paused, held or
  under the Esc menu.
- **Settings › Graphics › Falling water**: Remastered (default) / Classic, read every frame, greyed under the Classic
  look like the other look rows (B75); `--falling-water=classic|remastered`. F7 Classic shows the game's falls on the
  next frame. `--look=classic` (the sweep) never creates the runtime.
- **`--selftest-falling-water`** (dev builds): the switch, F7, the hold, the rate at ×1/×2/×4, stills, 60 fps clips,
  the cost. Commands in the README's Checks.

## Checks (commands and what they printed)

- `tools/unity.sh check`: `FFXU compile ok` (after merging ffxu-dev at `3cfa6144`).
- `tools/unity.sh test`: total 1342, passed 1335, failed 0, skipped 7 (`test-merge2.txt`). The first run after the merge
  failed only `ModdingTests.NativeCapsStopHugeAllocationsAndPatternDos` (120.5 ms against its 100 ms wall-clock bound,
  the load flake in BACKLOG); the rerun passed. The 22 falling-water tests (detection rule, flag, setting default and
  save, Classic keeps the game's falls, the clock at ×1/×2/×4 and held, mist only on sheets, flipbook, scroll) pass.
- `tools/xleft.sh sweep 7 15 27` on x-left with the merged player (`3cfa6144`): 3/3 PASS, 3 exact map/update
  matches, mean RGB difference 9.126 / 6.897 / 6.669 (`sweep-2.log`).
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- Live, field (x-left 1920×1080, `--devsave=11 --falling-water-walk=20,21/22,22`, stamp `20261206-122825-4033395`):
  PASS. 49 shapes, 10663 sheet triangles, 22 mist puffs; switch and F7 show the game's falls the next frame; held:
  still; water 0.998 / 1.000 / 1.000 s a second at ×1 / ×2 / ×4, largest frame step 12.7 / 26.4 / 12.1 ms; six
  clips of 360-361 frames, frame gap median and p95 16.7 ms.
- Live, battle (`--devsave=7 --battle=8,0,4`): PASS (stamp `20261206-123642-259188`). 10 shapes, 1040 sheet triangles,
  33 mist puffs; switch, F7 and held as above; water 1.001 / 1.000 / 1.000 s a second, largest frame step 8.5 / 8.2 /
  8.8 ms; six clips of 361 frames, frame gap median and p95 16.7 ms. The two cost runs repeat the switch, held and rate
  checks: PASS (largest frame step at ×4 in the battle cost run 30.6 ms, one slow frame; the limit is 250 ms).
- Frame-to-frame change over the falls in the clips (mean |Δ| per pixel, 300 frames each), the steps and flashes:
  | Clip | ×1 median / p95 | ×2 | ×4 | frames stepping (over 2× the median) ×1 / ×2 / ×4 |
  | --- | --- | --- | --- | --- |
  | Field, Classic | 0.42 / 0.58 | 0.46 / 0.76 | 0.55 / 1.22 | 0 / 2 / 6% |
  | Field, Remastered | 0.31 / 0.34 | 0.37 / 0.40 | 0.41 / 0.47 | 0 / 0 / 0% |
  | Battle, Classic | 1.37 / 2.99 | 1.04 / 4.01 | 0.41 / 5.53 | 13 / 34 / 17% |
  | Battle, Remastered | 1.35 / 1.52 | 1.41 / 1.46 | 1.40 / 1.47 | 0 / 0 / 0% |

  The game's falls change in bursts (an update's new UV state or flipbook frame); FFXU's move by the same amount
  every frame at every speed.

## Pictures and clips (`.scratch/falling-water/clips/`)

- Field: `field-classic.jpg`, `field-remastered.jpg`; `field-{classic,remastered}-x{1,2,4}.mp4` (6 s, 60 fps).
- Battle: `battle-classic.jpg`, `battle-remastered.jpg`; `battle-{classic,remastered}-x{1,2,4}.mp4` (6 s, 60 fps).

## Cost (x-left `--exclusive`, 1920×1080, Vulkan, uncapped, ×1; off / on / off / on, 8 s each, `--falling-water-cost=8`)

Besaid's field falls (`--devsave=11`, walk to `bsil05`; stamp `20261206-124540-525388`, player `3cfa6144`). GPU
during the run: others 0.0% on average, 0.5% at most. Frame counts 2110-2271 per 8 s window; the look drew in every
frame of the "on" windows and none of the "off" ones.

| Window | Main-thread work (minus waits) mean / p95 | Render thread mean / p95 | GPU mean / p95 | Gap mean (beside) |
| --- | --- | --- | --- | --- |
| off-1 (Classic) | 1.915 / 4.891 | 0.733 / 1.010 | 2.401 / 3.320 | 3.524 |
| on-1 (Remastered) | 2.088 / 5.674 | 0.750 / 1.026 | 2.661 / 4.026 | 3.792 |
| off-2 (Classic) | 1.928 / 5.033 | 0.758 / 1.010 | 2.431 / 3.325 | 3.576 |
| on-2 (Remastered) | 1.990 / 5.539 | 0.717 / 0.975 | 2.572 / 3.997 | 3.637 |
| **on − off** (mean of the pairs) | **+0.12 / +0.64** | **−0.01 / −0.01** | **+0.20 / +0.69** | +0.16 |

The budget (a guide) was 0.2 ms of GPU and under 0.1 ms of main-thread work: the GPU is on it, the main thread a
little over (the shapes follow the game's draws on each update; the p95 is the update frames). Well inside >100 fps
either way (p99 frame gap 7.1 ms on).

The Valefor and Garuda battle (`--devsave=7 --battle=8,0,4`; stamp `20261206-130302-968830`, player `3cfa6144`). GPU
during the run: others 0.0% on average, 0.5% at most. 2551-2601 frames per window.

| Window | Main-thread work mean / p95 | Render thread mean / p95 | GPU mean / p95 | Gap mean (beside) |
| --- | --- | --- | --- | --- |
| off-1 (Classic) | 1.794 / 3.564 | 0.697 / 0.919 | 1.807 / 1.835 | 3.076 |
| on-1 (Remastered) | 1.779 / 3.661 | 0.737 / 0.933 | 1.900 / 1.931 | 3.137 |
| off-2 (Classic) | 1.797 / 3.648 | 0.701 / 0.927 | 1.808 / 1.836 | 3.077 |
| on-2 (Remastered) | 1.798 / 3.710 | 0.715 / 0.929 | 1.897 / 1.932 | 3.085 |
| **on − off** | **−0.01 / +0.08** | **+0.03 / +0.01** | **+0.09 / +0.10** | +0.03 |

All numbers in ms (`live/cost-field.txt`, `live/cost-battle.txt`; p99 there too).

## What still reads wrong

- **The splashes are soft.** Blending a flipbook's 8 frames gives its mean picture: the spray burst beside the
  field's cliff, above the path (`clips/field-*.jpg`), is a steady soft white cloud where the game shows sparkling
  droplets that change each update. Steady was the aim (no flashing), but it reads flatter than the game.
- **The mist puffs read as discs.** Where the tall sheet lands, the soft round puffs show as pale circles against
  the sea (lower left of `field-remastered.jpg`).
- **The tall sheet is a little fainter** than Classic in the field still (left edge of both pictures); the cause is
  not measured yet (a first look for the review: the blend of the sheet's kept draw slots).
- **Clamped strips hold still.** A strip whose texture is clamped can't scroll; it gets a soft shimmer instead,
  which reads as water only from a distance.
- **No light.** The water is as bright as the game's texture times its vertex colour, as in the game; it ignores
  the room's light (the proper remaster below).
- Only Besaid's falls are on the list; other rooms with falls need surveying first (below).

## A proper water remaster (later)

The owner on the gallery (2026-12-06): "We can fix fix it at least, but we still do want to remaster the water
*properly*. I was not impressed by B or C, and C had rendering artifacts still even". This lane lands A (the game's
water, smoothed). B and C are not landed; their code is in the history (`b4ba3df`, step 2) for reference.

### What B and C got wrong

Frames are from the step 2 gallery recordings on x-left (1920×1080, 60 fps, ×1, frames saved at half size). The
source frames cited are kept in `.scratch/falling-water/later/frames/` (`battle-c-0030.jpg`, `battle-b-0060.jpg`,
`field-a-0120.jpg`, ...: place, style, frame number); the crops below are beside them in
`.scratch/falling-water/later/`.

C's rendering artifacts, concretely:
1. **Dashed white diagonals on the battle's cliff face** (every frame of the battle clip; crops
   `battle-c-vs-b-crop-0030.jpg`, `-0060`, `-0120`, `-0240`, C left, B right). C's wet-rock pass (shader pass 4) puts
   its glints in cells of world space (`floor(w.xz * .35 + w.y * .2)`); on a sloped rock face those cells line up into
   rows, so the twinkling glints read as rows of white dashes slanting across the cliff, two to four of them, the same
   in every frame. It is a screen-space pass on the scene's depth, so it also lit rock the water never touches.
2. **A grey veil over the battle's left half** (`battle-c-b-classic-0060.jpg`, C, B, Classic left to right): the
   drifting mist (14 big puffs per sheet, carried by a fixed wind) and the three additive light shafts per sheet sit
   in front of the cliff and the sea, so the whole left of the picture is lifted and flattened. Nothing in the scene
   casts those shafts: they come from a fixed light direction, not the room's sun.
3. **White specks on the field's upper cliff** (`field-c-vs-a-crop-0120.jpg`, C left, A right): the same glint cells
   on the rock above the stream, where no water is.

What B (and so C) got wrong beyond that:
- **The water doesn't read as water.** The sheet is three layers of value noise falling at fixed speeds, tinted a
  fixed blue-white, with no light, no thickness and no sense of volume. It looks like a curtain of static over the
  game's shape; next to Classic it is greyer and flatter.
- **It lost the game's body.** The outline came from the game's own texture times its vertex alpha, softened; so the
  thin streams became thin bright lines (`field-c-b-a-0060.jpg`: the stream on the left of each picture), and the
  big white burst under the field's cliff top (the game's splash flipbook) was replaced by small soft puffs that read
  as nothing.
- **The refraction is a smear.** The scene behind is copied once and shifted by the noise; with no depth or normal
  behind it, it reads as a blur band, not water.
- **The spray is noise, not spray.** 36 drops per sheet thrown in fixed arcs at fixed sizes, the same for a 400-unit
  fall and a 50-unit strip.
- **Nothing is lit.** The room's light, the time of day and the sky play no part; a fall in Macalania's blue night
  would look the same as Besaid's noon.

### What a proper remaster would need

- **Geometry and flow from the game's falls.** Keep this lane's detection and shapes (`FallingWaterRules`,
  `FallingWaterShapes`: the effect id list, the held shapes, the measured scroll), but build a real fall from them:
  a ribbon mesh along each sheet's centre line and width with enough rows to bend, a flow direction and speed per
  vertex from the game's own scroll (measured here) rather than a fixed 200 units a second, the lip and the landing
  found from the shape, not from its box. Strips become thin ribbons that follow their cliff.
- **The water's look.** A proper water shader: a flow-mapped normal map (two phases crossfaded, so it never resets),
  thickness from the centre of the ribbon to its edges, the scene behind refracted by that normal with the depth
  buffer (no smear where nothing is behind), Fresnel reflection of the room's sky colour, and foam where the flow
  breaks (the lip, rocks, the landing), all on the game's clock, smooth at every speed.
- **Where the water hits.** A splash that matches the fall's size: GPU particles (spray drops with a ballistic arc
  and fade, mist that grows and drifts and is lit), a foam ring on the pool or the sea at the landing (found from the
  scene's depth below the fall, not guessed), and a little ripple there. The game's own splash flipbook gives where
  and when; the remaster gives what it looks like.
- **Lighting.** The room's main light and ambient colour (lane R7's shadow light gives its direction), so the falls
  are lit as the rocks are, and dimmer at night or in Macalania's woods. Wet rock only where the water reaches (the
  ribbon's own footprint, a decal on the rock, not a screen-space pass), with no glint cells: a darker, glossier
  rock under a thin sheen.
- **Tested** like this lane: a `--selftest` on each place, a still and a 60 fps clip beside Classic at ×1, ×2 and ×4,
  the cost on x-left `--exclusive` (budget a guide: about 0.5 ms of GPU for Besaid's field, the biggest), and a choice
  gallery for the owner before building it everywhere.

### Which rooms it would cover

From this lane's survey (the developer saves' rooms; `README.md`, "What the game's falling water is made of"):
- **Besaid falls, field** (`bsil05`, developer save 11 and the walk 20, 21/22, 22): three tall sheets (`fp0`,
  `fp4`, `fp16`), about 25 strips down the cliffs, eight splashes. The biggest: the reference place.
- **Besaid falls, battle** (`bsil05_a`, developer save 7, `--battle=8,0,4`, the Valefor and Garuda fight): two
  sheets (`fp0`, `fp1`), a thin fall (`fp8`), strips (`fp2`-`fp5`), spray (`fp6`).
- **Macalania Woods, Lake Road** (`mcfr04`, developer save 55): a thin sheet down a trunk (`fp15`, 3 draws). Not yet
  on the list (no picture showed it as a fall in step 1's bounded survey): add it with the remaster.
- **Not yet surveyed**, as no developer save reaches them: rooms beyond the saves' starting rooms in Kilika, the
  Moonflow, Djose (the temple's falls), Guadosalam, Macalania's spring, the Calm Lands' gorge, Mt. Gagazet and
  Zanarkand.
  The remaster lane should start with a survey of those (the probe, `--falling-water-probe`, does it per room) with
  new developer saves there, and add each place to the list by its effect ids, as here.

## Left in `.scratch/falling-water/`

`REPORT.md`; `clips/` (the stills and clips above, 14 MB); `later/` (the B/C crops and source frames cited above);
`live/` and `live-*.txt` (the self-test outputs); `sweep-2.log`, `check-merge.txt`, `test-merge2.txt`; `tools/live.sh`
(the live runs). The gallery itself stays at `~/served-html/ffxu/falling-water/` (owner URL
http://x-boss:10435/ffxu/falling-water/index.html). Run folders on both boxes, `.scratch/xleft/` run copies, the
step 1/2 working files and `import/` are deleted.
