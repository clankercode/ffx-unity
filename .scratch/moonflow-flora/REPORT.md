ready bd0a80163

# B578 moonflow-flora

Owner reports (build 227): genk00 "the remastered ferns don't really fit the local flora here"; genk01 "the movement of
the lillies and grasses here (in the water) are a bit too vigorous ... moonflow is pretty chill".

## What changed

- **Moonflow region set** (`FloraSet.Moonflow`, every `genk*` room): the room is classed Field, so the generic
  Remastered ferns and generated bushes are gone. Only the Forest-density wildflowers and grass remain.
  The room's own small plants are re-instanced:
  - water lilies, blossoms and reeds onto its still water;
  - bank tufts onto its banks.
  Only families the room repeats (4+ islands of one material and shape) are copied. Each copy wears the room's own
  foliage copy of its material, texture and baked light. Bank copies drape on their own ground and never cross a step.
  Water copies go only where their whole turned footprint lies on open water, 0.2 m off the walk.
- **Still-water sway profile** (every room with level water, not only the Moonflow):
  - a plant floating on or standing in still water sways with tree-like stiffness (≥ 0.82) and 0.35 of the amplitude;
  - "still water" means: foot ≤ 0.5 m above the level and ≤ 4.5 m below it, top ≤ 1 m under the level, foot inside
    the water's extent, ≤ 2.5 m tall, never sea grass;
  - the room log counts the islands that took it (`N still-water island(s)`).
- Hero-mesh table is read only for Macalania. Before this, Moonflow rooms paid 13-52 ms of main-thread set-up in `Begin`.
- Own `Assets:moonflow` timing step; stable per-room seed (FNV-1a of the room name).
- Worker time (round 4, 66eae9c3a). In the first solo census, Native's foliage worker in genk01 ran 176 ms longer
  than today's look, so the 2.0 s cover ran out: 20 frames were drawn before the plants, against 0 for today's look.
  Two causes, both fixed:
  - Moonflow rooms ran the scene classifier, a pass over every triangle for Macalania's crystal pieces, lake and vine
    restyle. It took 94 ms and placed nothing in the Moonflow. `FloraRegions.ClassifiesScene` is now true only for
    Macalania, and the Moonflow skips the pass.
  - The Moonflow copies (80 ms) ran after the other worker steps. They now build on a second frame worker beside
    steps 7-8. `FoliageRuntime.SideWork` joins them: whichever thread claims the work first runs it, so a full pool
    never leaves the join waiting.
  - Tests: `FoliageSideWorkTests` (6) and `OnlyMacalaniaClassifiesTheScene` (3 cases). Filtered EditMode 262/262.
  - Review r4 (d4464839e): a cancelled room never starts the side work on a frame worker (the token goes to
    `FrameWorkers.Run` and is checked again before the claim); tests for start-then-join, a cancelled start and an
    exception thrown on the worker thread.

## Chosen look: Native — and why

Native: one copy per water plant, three per four bank plants, no generated bushes or ferns.
- **Owner's words**: the owner asked for flora that fits *this* region. Native uses only the plants the game itself put in
  the Moonflow, so nothing foreign appears; it is fuller than Classic but reads as the same place.
- **Lush** doubles the copies and keeps generated meadow clumps on the banks: the clumps are the generic look the owner
  objected to, and it costs more (draws/tris below).
- **Field** (no copies) fixes the ferns but leaves the water as sparse as Classic: it misses "redesign the flora".
- Gallery: http://x-boss:10435/ffxu/moonflow-flora/index.html (per-shot flip/compare vs Classic and today's look).

## Pictures

Gallery assets (JPEG copies of the shots below, plus the genk01 clip):

- `~/served-html/ffxu/moonflow-flora/assets/r3-genk00-default-classic.jpg`
- `~/served-html/ffxu/moonflow-flora/assets/r3-genk00-default-rem.jpg`
- `~/served-html/ffxu/moonflow-flora/assets/r3-genk00-field-rem.jpg`
- `~/served-html/ffxu/moonflow-flora/assets/r3-genk00-lush-rem.jpg`
- `~/served-html/ffxu/moonflow-flora/assets/r3-genk00-native-rem.jpg`
- `~/served-html/ffxu/moonflow-flora/assets/r3-genk01-default-classic.jpg`
- `~/served-html/ffxu/moonflow-flora/assets/r3-genk01-default-rem.jpg`
- `~/served-html/ffxu/moonflow-flora/assets/r3-genk01-field-rem.jpg`
- `~/served-html/ffxu/moonflow-flora/assets/r3-genk01-lush-rem.jpg`
- `~/served-html/ffxu/moonflow-flora/assets/r3-genk01-native-rem.jpg`
- `~/served-html/ffxu/moonflow-flora/assets/r3-genk15-default-classic.jpg`
- `~/served-html/ffxu/moonflow-flora/assets/r3-genk15-default-rem.jpg`
- `~/served-html/ffxu/moonflow-flora/assets/r3-genk15-field-rem.jpg`
- `~/served-html/ffxu/moonflow-flora/assets/r3-genk15-lush-rem.jpg`
- `~/served-html/ffxu/moonflow-flora/assets/r3-genk15-native-rem.jpg`
- `~/served-html/ffxu/moonflow-flora/r3-genk01-native-clip.mp4`

Raw player shots (x-left, devsave 47, round r3):

- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-default/shots/00-map-genk-genk00-classic.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-default/shots/00-map-genk-genk00-foliage.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-default/shots/00-map-genk-genk00-owner-classic.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-default/shots/00-map-genk-genk00-owner-remastered.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-default/shots/00-map-genk-genk00-plants-classic.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-default/shots/00-map-genk-genk00-plants-diff8-current.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-default/shots/00-map-genk-genk00-plants-diff8-grass.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-default/shots/00-map-genk-genk00-plants-diff8-translucency.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-default/shots/00-map-genk-genk00-plants-diff8-variation.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-default/shots/00-map-genk-genk00-plants-diff8-wind.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-default/shots/00-map-genk-genk00-plants-foliage.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-default/shots/00-map-genk-genk00-plants-only-current.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-default/shots/00-map-genk-genk00-plants-only-grass.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-default/shots/00-map-genk-genk00-plants-only-translucency.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-default/shots/00-map-genk-genk00-plants-only-variation.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-default/shots/00-map-genk-genk00-plants-only-wind.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-default/shots/00-map-genk-genk00-plants-r6.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-default/shots/00-map-genk-genk00-plants.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-field/shots/00-map-genk-genk00-classic.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-field/shots/00-map-genk-genk00-foliage.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-field/shots/00-map-genk-genk00-owner-classic.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-field/shots/00-map-genk-genk00-owner-remastered.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-field/shots/00-map-genk-genk00-plants-classic.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-field/shots/00-map-genk-genk00-plants-diff8-current.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-field/shots/00-map-genk-genk00-plants-diff8-grass.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-field/shots/00-map-genk-genk00-plants-diff8-translucency.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-field/shots/00-map-genk-genk00-plants-diff8-variation.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-field/shots/00-map-genk-genk00-plants-diff8-wind.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-field/shots/00-map-genk-genk00-plants-foliage.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-field/shots/00-map-genk-genk00-plants-only-current.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-field/shots/00-map-genk-genk00-plants-only-grass.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-field/shots/00-map-genk-genk00-plants-only-translucency.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-field/shots/00-map-genk-genk00-plants-only-variation.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-field/shots/00-map-genk-genk00-plants-only-wind.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-field/shots/00-map-genk-genk00-plants-r6.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-field/shots/00-map-genk-genk00-plants.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-lush/shots/00-map-genk-genk00-classic.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-lush/shots/00-map-genk-genk00-foliage.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-lush/shots/00-map-genk-genk00-owner-classic.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-lush/shots/00-map-genk-genk00-owner-remastered.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-lush/shots/00-map-genk-genk00-plants-classic.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-lush/shots/00-map-genk-genk00-plants-diff8-current.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-lush/shots/00-map-genk-genk00-plants-diff8-grass.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-lush/shots/00-map-genk-genk00-plants-diff8-translucency.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-lush/shots/00-map-genk-genk00-plants-diff8-variation.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-lush/shots/00-map-genk-genk00-plants-diff8-wind.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-lush/shots/00-map-genk-genk00-plants-foliage.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-lush/shots/00-map-genk-genk00-plants-only-current.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-lush/shots/00-map-genk-genk00-plants-only-grass.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-lush/shots/00-map-genk-genk00-plants-only-translucency.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-lush/shots/00-map-genk-genk00-plants-only-variation.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-lush/shots/00-map-genk-genk00-plants-only-wind.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-lush/shots/00-map-genk-genk00-plants-r6.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-lush/shots/00-map-genk-genk00-plants.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-native/shots/00-map-genk-genk00-classic.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-native/shots/00-map-genk-genk00-foliage.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-native/shots/00-map-genk-genk00-owner-classic.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-native/shots/00-map-genk-genk00-owner-remastered.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-native/shots/00-map-genk-genk00-plants-classic.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-native/shots/00-map-genk-genk00-plants-diff8-current.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-native/shots/00-map-genk-genk00-plants-diff8-grass.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-native/shots/00-map-genk-genk00-plants-diff8-translucency.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-native/shots/00-map-genk-genk00-plants-diff8-variation.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-native/shots/00-map-genk-genk00-plants-diff8-wind.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-native/shots/00-map-genk-genk00-plants-foliage.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-native/shots/00-map-genk-genk00-plants-only-current.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-native/shots/00-map-genk-genk00-plants-only-grass.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-native/shots/00-map-genk-genk00-plants-only-translucency.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-native/shots/00-map-genk-genk00-plants-only-variation.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-native/shots/00-map-genk-genk00-plants-only-wind.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-native/shots/00-map-genk-genk00-plants-r6.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk00-native/shots/00-map-genk-genk00-plants.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-default/shots/00-map-genk-genk01-classic.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-default/shots/00-map-genk-genk01-foliage.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-default/shots/00-map-genk-genk01-owner-classic.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-default/shots/00-map-genk-genk01-owner-remastered.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-default/shots/00-map-genk-genk01-plants-classic.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-default/shots/00-map-genk-genk01-plants-diff8-current.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-default/shots/00-map-genk-genk01-plants-diff8-grass.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-default/shots/00-map-genk-genk01-plants-diff8-translucency.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-default/shots/00-map-genk-genk01-plants-diff8-variation.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-default/shots/00-map-genk-genk01-plants-diff8-wind.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-default/shots/00-map-genk-genk01-plants-foliage.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-default/shots/00-map-genk-genk01-plants-only-current.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-default/shots/00-map-genk-genk01-plants-only-grass.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-default/shots/00-map-genk-genk01-plants-only-translucency.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-default/shots/00-map-genk-genk01-plants-only-variation.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-default/shots/00-map-genk-genk01-plants-only-wind.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-default/shots/00-map-genk-genk01-plants-r6.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-default/shots/00-map-genk-genk01-plants.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-default/shots/00-map-genk-genk01-underwater-classic.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-default/shots/00-map-genk-genk01-underwater-diff8-current.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-default/shots/00-map-genk-genk01-underwater-diff8-grass.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-default/shots/00-map-genk-genk01-underwater-diff8-translucency.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-default/shots/00-map-genk-genk01-underwater-diff8-variation.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-default/shots/00-map-genk-genk01-underwater-diff8-wind.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-default/shots/00-map-genk-genk01-underwater-foliage.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-default/shots/00-map-genk-genk01-underwater-only-current.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-default/shots/00-map-genk-genk01-underwater-only-grass.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-default/shots/00-map-genk-genk01-underwater-only-translucency.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-default/shots/00-map-genk-genk01-underwater-only-variation.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-default/shots/00-map-genk-genk01-underwater-only-wind.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-default/shots/00-map-genk-genk01-underwater-r6.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-field/shots/00-map-genk-genk01-classic.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-field/shots/00-map-genk-genk01-foliage.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-field/shots/00-map-genk-genk01-owner-classic.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-field/shots/00-map-genk-genk01-owner-remastered.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-field/shots/00-map-genk-genk01-plants-classic.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-field/shots/00-map-genk-genk01-plants-diff8-current.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-field/shots/00-map-genk-genk01-plants-diff8-grass.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-field/shots/00-map-genk-genk01-plants-diff8-translucency.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-field/shots/00-map-genk-genk01-plants-diff8-variation.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-field/shots/00-map-genk-genk01-plants-diff8-wind.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-field/shots/00-map-genk-genk01-plants-foliage.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-field/shots/00-map-genk-genk01-plants-only-current.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-field/shots/00-map-genk-genk01-plants-only-grass.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-field/shots/00-map-genk-genk01-plants-only-translucency.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-field/shots/00-map-genk-genk01-plants-only-variation.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-field/shots/00-map-genk-genk01-plants-only-wind.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-field/shots/00-map-genk-genk01-plants-r6.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-field/shots/00-map-genk-genk01-plants.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-field/shots/00-map-genk-genk01-underwater-classic.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-field/shots/00-map-genk-genk01-underwater-diff8-current.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-field/shots/00-map-genk-genk01-underwater-diff8-grass.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-field/shots/00-map-genk-genk01-underwater-diff8-translucency.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-field/shots/00-map-genk-genk01-underwater-diff8-variation.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-field/shots/00-map-genk-genk01-underwater-diff8-wind.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-field/shots/00-map-genk-genk01-underwater-foliage.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-field/shots/00-map-genk-genk01-underwater-only-current.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-field/shots/00-map-genk-genk01-underwater-only-grass.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-field/shots/00-map-genk-genk01-underwater-only-translucency.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-field/shots/00-map-genk-genk01-underwater-only-variation.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-field/shots/00-map-genk-genk01-underwater-only-wind.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-field/shots/00-map-genk-genk01-underwater-r6.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-lush/shots/00-map-genk-genk01-classic.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-lush/shots/00-map-genk-genk01-foliage.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-lush/shots/00-map-genk-genk01-owner-classic.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-lush/shots/00-map-genk-genk01-owner-remastered.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-lush/shots/00-map-genk-genk01-plants-classic.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-lush/shots/00-map-genk-genk01-plants-diff8-current.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-lush/shots/00-map-genk-genk01-plants-diff8-grass.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-lush/shots/00-map-genk-genk01-plants-diff8-translucency.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-lush/shots/00-map-genk-genk01-plants-diff8-variation.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-lush/shots/00-map-genk-genk01-plants-diff8-wind.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-lush/shots/00-map-genk-genk01-plants-foliage.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-lush/shots/00-map-genk-genk01-plants-only-current.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-lush/shots/00-map-genk-genk01-plants-only-grass.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-lush/shots/00-map-genk-genk01-plants-only-translucency.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-lush/shots/00-map-genk-genk01-plants-only-variation.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-lush/shots/00-map-genk-genk01-plants-only-wind.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-lush/shots/00-map-genk-genk01-plants-r6.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-lush/shots/00-map-genk-genk01-plants.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-lush/shots/00-map-genk-genk01-underwater-classic.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-lush/shots/00-map-genk-genk01-underwater-diff8-current.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-lush/shots/00-map-genk-genk01-underwater-diff8-grass.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-lush/shots/00-map-genk-genk01-underwater-diff8-translucency.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-lush/shots/00-map-genk-genk01-underwater-diff8-variation.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-lush/shots/00-map-genk-genk01-underwater-diff8-wind.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-lush/shots/00-map-genk-genk01-underwater-foliage.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-lush/shots/00-map-genk-genk01-underwater-only-current.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-lush/shots/00-map-genk-genk01-underwater-only-grass.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-lush/shots/00-map-genk-genk01-underwater-only-translucency.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-lush/shots/00-map-genk-genk01-underwater-only-variation.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-lush/shots/00-map-genk-genk01-underwater-only-wind.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-lush/shots/00-map-genk-genk01-underwater-r6.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-native/shots/00-map-genk-genk01-classic.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-native/shots/00-map-genk-genk01-foliage.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-native/shots/00-map-genk-genk01-owner-classic.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-native/shots/00-map-genk-genk01-owner-remastered.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-native/shots/00-map-genk-genk01-plants-classic.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-native/shots/00-map-genk-genk01-plants-diff8-current.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-native/shots/00-map-genk-genk01-plants-diff8-grass.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-native/shots/00-map-genk-genk01-plants-diff8-translucency.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-native/shots/00-map-genk-genk01-plants-diff8-variation.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-native/shots/00-map-genk-genk01-plants-diff8-wind.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-native/shots/00-map-genk-genk01-plants-foliage.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-native/shots/00-map-genk-genk01-plants-only-current.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-native/shots/00-map-genk-genk01-plants-only-grass.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-native/shots/00-map-genk-genk01-plants-only-translucency.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-native/shots/00-map-genk-genk01-plants-only-variation.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-native/shots/00-map-genk-genk01-plants-only-wind.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-native/shots/00-map-genk-genk01-plants-r6.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-native/shots/00-map-genk-genk01-plants.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-native/shots/00-map-genk-genk01-underwater-classic.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-native/shots/00-map-genk-genk01-underwater-diff8-current.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-native/shots/00-map-genk-genk01-underwater-diff8-grass.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-native/shots/00-map-genk-genk01-underwater-diff8-translucency.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-native/shots/00-map-genk-genk01-underwater-diff8-variation.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-native/shots/00-map-genk-genk01-underwater-diff8-wind.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-native/shots/00-map-genk-genk01-underwater-foliage.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-native/shots/00-map-genk-genk01-underwater-only-current.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-native/shots/00-map-genk-genk01-underwater-only-grass.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-native/shots/00-map-genk-genk01-underwater-only-translucency.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-native/shots/00-map-genk-genk01-underwater-only-variation.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-native/shots/00-map-genk-genk01-underwater-only-wind.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk01-native/shots/00-map-genk-genk01-underwater-r6.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-default/shots/00-map-genk-genk15-classic.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-default/shots/00-map-genk-genk15-foliage.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-default/shots/00-map-genk-genk15-plants-classic.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-default/shots/00-map-genk-genk15-plants-diff8-current.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-default/shots/00-map-genk-genk15-plants-diff8-grass.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-default/shots/00-map-genk-genk15-plants-diff8-translucency.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-default/shots/00-map-genk-genk15-plants-diff8-variation.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-default/shots/00-map-genk-genk15-plants-diff8-wind.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-default/shots/00-map-genk-genk15-plants-foliage.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-default/shots/00-map-genk-genk15-plants-only-current.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-default/shots/00-map-genk-genk15-plants-only-grass.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-default/shots/00-map-genk-genk15-plants-only-translucency.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-default/shots/00-map-genk-genk15-plants-only-variation.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-default/shots/00-map-genk-genk15-plants-only-wind.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-default/shots/00-map-genk-genk15-plants-r6.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-default/shots/00-map-genk-genk15-plants.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-default/shots/00-map-genk-genk15-underwater-classic.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-default/shots/00-map-genk-genk15-underwater-diff8-current.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-default/shots/00-map-genk-genk15-underwater-diff8-grass.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-default/shots/00-map-genk-genk15-underwater-diff8-translucency.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-default/shots/00-map-genk-genk15-underwater-diff8-variation.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-default/shots/00-map-genk-genk15-underwater-diff8-wind.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-default/shots/00-map-genk-genk15-underwater-foliage.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-default/shots/00-map-genk-genk15-underwater-only-current.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-default/shots/00-map-genk-genk15-underwater-only-grass.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-default/shots/00-map-genk-genk15-underwater-only-translucency.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-default/shots/00-map-genk-genk15-underwater-only-variation.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-default/shots/00-map-genk-genk15-underwater-only-wind.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-default/shots/00-map-genk-genk15-underwater-r6.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-field/shots/00-map-genk-genk15-classic.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-field/shots/00-map-genk-genk15-foliage.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-field/shots/00-map-genk-genk15-plants-classic.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-field/shots/00-map-genk-genk15-plants-diff8-current.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-field/shots/00-map-genk-genk15-plants-diff8-grass.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-field/shots/00-map-genk-genk15-plants-diff8-translucency.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-field/shots/00-map-genk-genk15-plants-diff8-variation.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-field/shots/00-map-genk-genk15-plants-diff8-wind.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-field/shots/00-map-genk-genk15-plants-foliage.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-field/shots/00-map-genk-genk15-plants-only-current.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-field/shots/00-map-genk-genk15-plants-only-grass.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-field/shots/00-map-genk-genk15-plants-only-translucency.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-field/shots/00-map-genk-genk15-plants-only-variation.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-field/shots/00-map-genk-genk15-plants-only-wind.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-field/shots/00-map-genk-genk15-plants-r6.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-field/shots/00-map-genk-genk15-plants.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-field/shots/00-map-genk-genk15-underwater-classic.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-field/shots/00-map-genk-genk15-underwater-diff8-current.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-field/shots/00-map-genk-genk15-underwater-diff8-grass.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-field/shots/00-map-genk-genk15-underwater-diff8-translucency.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-field/shots/00-map-genk-genk15-underwater-diff8-variation.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-field/shots/00-map-genk-genk15-underwater-diff8-wind.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-field/shots/00-map-genk-genk15-underwater-foliage.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-field/shots/00-map-genk-genk15-underwater-only-current.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-field/shots/00-map-genk-genk15-underwater-only-grass.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-field/shots/00-map-genk-genk15-underwater-only-translucency.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-field/shots/00-map-genk-genk15-underwater-only-variation.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-field/shots/00-map-genk-genk15-underwater-only-wind.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-field/shots/00-map-genk-genk15-underwater-r6.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-lush/shots/00-map-genk-genk15-classic.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-lush/shots/00-map-genk-genk15-foliage.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-lush/shots/00-map-genk-genk15-plants-classic.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-lush/shots/00-map-genk-genk15-plants-diff8-current.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-lush/shots/00-map-genk-genk15-plants-diff8-grass.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-lush/shots/00-map-genk-genk15-plants-diff8-translucency.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-lush/shots/00-map-genk-genk15-plants-diff8-variation.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-lush/shots/00-map-genk-genk15-plants-diff8-wind.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-lush/shots/00-map-genk-genk15-plants-foliage.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-lush/shots/00-map-genk-genk15-plants-only-current.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-lush/shots/00-map-genk-genk15-plants-only-grass.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-lush/shots/00-map-genk-genk15-plants-only-translucency.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-lush/shots/00-map-genk-genk15-plants-only-variation.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-lush/shots/00-map-genk-genk15-plants-only-wind.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-lush/shots/00-map-genk-genk15-plants-r6.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-lush/shots/00-map-genk-genk15-plants.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-lush/shots/00-map-genk-genk15-underwater-classic.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-lush/shots/00-map-genk-genk15-underwater-diff8-current.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-lush/shots/00-map-genk-genk15-underwater-diff8-grass.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-lush/shots/00-map-genk-genk15-underwater-diff8-translucency.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-lush/shots/00-map-genk-genk15-underwater-diff8-variation.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-lush/shots/00-map-genk-genk15-underwater-diff8-wind.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-lush/shots/00-map-genk-genk15-underwater-foliage.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-lush/shots/00-map-genk-genk15-underwater-only-current.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-lush/shots/00-map-genk-genk15-underwater-only-grass.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-lush/shots/00-map-genk-genk15-underwater-only-translucency.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-lush/shots/00-map-genk-genk15-underwater-only-variation.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-lush/shots/00-map-genk-genk15-underwater-only-wind.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-lush/shots/00-map-genk-genk15-underwater-r6.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-native/shots/00-map-genk-genk15-classic.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-native/shots/00-map-genk-genk15-foliage.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-native/shots/00-map-genk-genk15-plants-classic.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-native/shots/00-map-genk-genk15-plants-diff8-current.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-native/shots/00-map-genk-genk15-plants-diff8-grass.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-native/shots/00-map-genk-genk15-plants-diff8-translucency.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-native/shots/00-map-genk-genk15-plants-diff8-variation.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-native/shots/00-map-genk-genk15-plants-diff8-wind.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-native/shots/00-map-genk-genk15-plants-foliage.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-native/shots/00-map-genk-genk15-plants-only-current.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-native/shots/00-map-genk-genk15-plants-only-grass.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-native/shots/00-map-genk-genk15-plants-only-translucency.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-native/shots/00-map-genk-genk15-plants-only-variation.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-native/shots/00-map-genk-genk15-plants-only-wind.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-native/shots/00-map-genk-genk15-plants-r6.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-native/shots/00-map-genk-genk15-plants.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-native/shots/00-map-genk-genk15-underwater-classic.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-native/shots/00-map-genk-genk15-underwater-diff8-current.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-native/shots/00-map-genk-genk15-underwater-diff8-grass.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-native/shots/00-map-genk-genk15-underwater-diff8-translucency.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-native/shots/00-map-genk-genk15-underwater-diff8-variation.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-native/shots/00-map-genk-genk15-underwater-diff8-wind.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-native/shots/00-map-genk-genk15-underwater-foliage.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-native/shots/00-map-genk-genk15-underwater-only-current.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-native/shots/00-map-genk-genk15-underwater-only-grass.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-native/shots/00-map-genk-genk15-underwater-only-translucency.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-native/shots/00-map-genk-genk15-underwater-only-variation.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-native/shots/00-map-genk-genk15-underwater-only-wind.png`
- `/data/projects/ffx-unity-wt/moonflow-flora/.scratch/moonflow-flora/runs/r3-genk15-native/shots/00-map-genk-genk15-underwater-r6.png`

## Census (13 genk rooms) — cost before (today's look) and after (Native)

Solo round 4 (x-left exclusive, one room at a time, the 66eae9c3a player). Today's look was run solo only on the
five rooms that are Forest under it. The other eight are Field under both looks: the shared-box census shows them
with no ferns, tufts or bushes under today's look either, and Native adds no copies there (no family repeats), so
the plants don't change in those rooms; only the set-up path does (under 1.0 ms main-thread, 5.0 in genk10).

| room | today's look (default set) | Native |
|---|---|---|
| genk00 | Forest f661 t0 b642 28.5 8.5[Assets:vines] | Field f0 t794 b0 22.5 6.8[Assets:detail] · 0+707 r302 d32 t1684 w68.8 |
| genk16 | Forest f0 t0 b0 5.8 3.1[Assets:moonflow] | Field f0 t0 b0 8.7 5.7[Assets:moonflow] · 0+0 r0 d0 t0 w7.6 |
| genk09 | Forest f0 t0 b0 15.4 5.5[Assets:swapMesh] | Field f0 t0 b0 21.6 4.6[Assets:swapMesh] |
| genk01 | Forest f295 t0 b82 31.3 6.6[Assets:underwater] | Field f0 t354 b0 33.3 6.7[Assets:underwater] · 465+25 r14 d17 t1010 w73.9 |
| genk15 | Forest f0 t0 b86 33.1 8.1[Assets:swapMesh] | Field f0 t0 b0 29.9 6.5[Assets:moonflow] · 154+39 r5 d13 t386 w41.2 |
| genk04 | - | Field f0 t0 b0 1.0 0.7[Extract] |
| genk05 | - | Field f0 t0 b0 0.8 0.3[Probe] |
| genk11 | - | Field f0 t0 b0 0.4 0.2[Probe] |
| genk12 | - | Field f0 t0 b0 0.7 0.3[Probe] |
| genk02 | - | Field f0 t0 b0 0.7 0.3[Probe] |
| genk06 | - | Field f0 t0 b0 0.4 0.2[Probe] |
| genk13 | - | Field f0 t0 b0 0.5 0.3[Probe] |
| genk10 | - | Field f0 t0 b0 5.0 2.6[Assets:moonflow] |

Cell: biome, ferns (f), tall tufts (t), bushes (b), main-thread set-up ms, longest set-up frame ms [phase] · copies water+bank, refused, draws (d), triangles (t), worker ms (off the main thread).

## Build time and pop-in (one room at a time, x-left exclusive)

The lead asked (12-21): run the census one room at a time with nothing else on x-left, and say whether the Native
plants appear late, after the room is first drawn. Each row below is one exclusive run (the GPU lock held alone, so no
other player ran on x-left), devsave 47, jumped straight into the room. "Frames drawn before the plants" is the count of
frames the room was shown uncovered while its foliage was still being built: 0 means every plant was there on the
first frame; anything above 0 is pop-in. The reveal hold keeps the room covered up to 2.0 s while the foliage builds.

| room | set | copies w+b | Moonflow worker ms | whole foliage worker ms | reveal hold ms | frames drawn before the plants (pop-in) | 2 s timeout | main-thread set-up ms | longest set-up frame |
|---|---|---|---|---|---|---|---|---|---|
| genk00 | today's | - | - | 560.3 | 672 | 0 | no | 28.5 | 8.5 [Assets:vines] |
| genk00 | Native | 0+707 | 68.8 | 615.8 | 716 | 0 | no | 22.5 | 6.8 [Assets:detail] |
| genk01 | today's | - | - | 1374.2 | 1548 | 0 | no | 31.3 | 6.6 [Assets:underwater] |
| genk01 | Native | 465+25 | 73.9 | 1444.0 | 1654 | 0 | no | 33.3 | 6.7 [Assets:underwater] |
| genk02 | Native | - | - | 46.5 | 134 | 0 | no | 0.7 | 0.3 [Probe] |
| genk04 | Native | - | - | 8.2 | 109 | 0 | no | 1.0 | 0.7 [Extract] |
| genk05 | Native | - | - | 100.8 | 210 | 0 | no | 0.8 | 0.3 [Probe] |
| genk06 | Native | - | - | 7.3 | 57 | 0 | no | 0.4 | 0.2 [Probe] |
| genk09 | today's | - | - | 545.6 | 0 | 85 | no | 15.4 | 5.5 [Assets:swapMesh] |
| genk09 | Native | - | - | 580.3 | 0 | 91 | no | 21.6 | 4.6 [Assets:swapMesh] |
| genk10 | Native | - | - | 300.5 | 417 | 0 | no | 5.0 | 2.6 [Assets:moonflow] |
| genk11 | Native | - | - | 6.8 | 48 | 0 | no | 0.4 | 0.2 [Probe] |
| genk12 | Native | - | - | 98.2 | 182 | 0 | no | 0.7 | 0.3 [Probe] |
| genk13 | Native | - | - | 7.5 | 91 | 0 | no | 0.5 | 0.3 [Probe] |
| genk15 | today's | - | - | 1114.7 | 1305 | 0 | no | 33.1 | 8.1 [Assets:swapMesh] |
| genk15 | Native | 154+39 | 41.2 | 981.5 | 1177 | 0 | no | 29.9 | 6.5 [Assets:moonflow] |
| genk16 | today's | - | - | 251.2 | 321 | 0 | no | 5.8 | 3.1 [Assets:moonflow] |
| genk16 | Native | 0+0 | 7.6 | 220.9 | 352 | 0 | no | 8.7 | 5.7 [Assets:moonflow] |

Bar (lead, 12-21): Native must show no more late frames than today's look, room by room. A worker-thread cost is
fine when the plants are there on the first frame.

**Bar met.** Per room, Native draws no more late frames than today's look:

- 12 of the 13 rooms show 0 frames before the plants under Native, every one inside the reveal hold, and none hit
  the 2.0 s timeout. The heaviest are genk01 (1444 ms worker, hold 1654 ms) and genk15 (982 ms, hold 1177 ms).
- genk01: Native's worker is 70 ms longer than today's (1444 vs 1374 ms), all hidden by the hold: 0 late frames both.
  In round 3 the same room drew 20 late frames under Native (worker 1863 ms, timeout). The two fixes above removed it.
- genk15: Native is faster than today's look (982 vs 1115 ms), 0 late frames both.
- genk00 +56 ms, genk16 −30 ms; 0 late frames both.
- genk09 is the one room with late frames, and it has them under **both** looks: the game shows it with no cover
  ("shown without a reveal hold (covered=False, allowed=True ...)"), so there is no hold and the whole worker time is
  drawn. Today's 85 frames vs Native's 91 on one run each. Native places no copies there (no family repeats); the
  only difference is the Field biome instead of Forest. Repeats: four runs each, x-left exclusive, the same 66eae9c3a player: today's 85 / 87 / 82 / 93 frames (mean 86.8, worker 546-591 ms), Native 91 / 87 / 77 / 78 (mean 83.3, worker 543-745 ms). The two looks overlap; Native is no worse. Run folders rep9-native-1..3 and rep9-default-1..3.
  The lead accepted this (12-21): not caused by this lane; follow-up below.
- For contrast, the first census ran rooms in parallel on a shared x-left (not solo). There, today's look drew 43
  (genk01) and 52 (genk15) late frames after the 2 s timeout, and Native 75/40/12 (genk01/genk15/genk00). Contention
  on the box made those (Native's also predate the round-4 fixes); solo, both looks are 0 in all three.

## Cost (exclusive, x-left)

Player built from 66eae9c3a (d4464839e changes only what a cancelled room does), devsave 47, 1861×1024 uncapped, `--foliage-cost=8` (8 s × 2 rounds per phase, phases added one by one).
Main-thread work, not the gap between frames. The full set is the last phase of each run: today's `+detail` and
Native's `+moonflow`.

| room | set | main-thread work ms (mean / p95 / p99) | render thread ms (mean / p95) | GPU ms (mean / p95 / p99) | draws |
|---|---|---|---|---|---|
| genk00 | today's | 3.001 / 4.251 / 4.768 | 1.355 / 1.902 | 3.518 / 5.242 / 5.675 | 929 |
| genk00 | Native | 3.168 / 4.433 / 5.102 | 1.575 / 2.217 | 3.640 / 5.488 / 5.734 | 979 |
| genk01 | today's | 3.740 / 6.861 / 7.736 | 1.545 / 2.045 | 5.975 / 7.363 / 7.630 | 1146 |
| genk01 | Native | 3.494 / 6.654 / 7.521 | 1.654 / 2.160 | 5.429 / 7.319 / 7.357 | 1171 |

- genk00 (707 bank copies, 32 draws): Native costs +0.17 ms main, +0.22 ms render and +0.12 ms GPU in total. The
  `+moonflow` phase alone adds +0.23 main, +0.17 GPU and +50 draws; dropping the 642 generated bushes gives back
  only a little, because they were already cheap.
- genk01 (490 copies, 17 draws): Native comes out lower on main (−0.25 ms) and GPU (−0.55 ms) and +0.11 ms on render.
  The `+moonflow` phase alone is −0.03 main and −0.09 GPU (within noise). This is the busiest Moonflow room, and its
  cost is flat.
- Raw log (every phase):

```
== cost-c2-genk00-default: status 0 stamp 20261221-072643-1493040
  cost (8 s x2 rounds/phase, uncapped, 1861x1024; plants=23, blades=6887, cover=1777, moss=30m, bushes=642, underwater=0, detail=2674, path=0m, joints=0, vines=402, heroes=0, moonflow=0):
    cost off         : main-work 2.505 ms (p95 3.549, p99 3.884, d0.000), render 0.795 ms (p95 1.077, p99 1.313), GPU 2.890 ms (p95 4.150, p99 4.183, d0.000), gap 4.12 ms (p95 4.96), n=3820, draws 667, setpass 258
    cost r6          : main-work 2.801 ms (p95 3.914, p99 4.320, d+0.296), render 0.975 ms (p95 1.317, p99 1.655), GPU 3.195 ms (p95 4.572, p99 4.600, d+0.305), gap 4.57 ms (p95 5.51), n=3439, draws 843, setpass 296
    cost +cover      : main-work 2.945 ms (p95 4.141, p99 4.590, d+0.145), render 1.196 ms (p95 1.670, p99 1.983), GPU 3.336 ms (p95 4.644, p99 4.666, d+0.140), gap 4.79 ms (p95 5.79), n=3285, draws 887, setpass 352
    cost +moss       : main-work 2.896 ms (p95 4.089, p99 4.528, d-0.049), render 1.205 ms (p95 1.675, p99 1.882), GPU 3.408 ms (p95 5.021, p99 5.474, d+0.072), gap 4.80 ms (p95 5.73), n=3272, draws 891, setpass 355
    cost +bushes     : main-work 2.891 ms (p95 4.033, p99 4.486, d-0.006), render 1.237 ms (p95 1.710, p99 2.020), GPU 3.434 ms (p95 4.966, p99 5.606, d+0.026), gap 4.84 ms (p95 5.78), n=3247, draws 895, setpass 359
    cost +underwater : main-work 2.930 ms (p95 4.136, p99 4.568, d+0.040), render 1.230 ms (p95 1.705, p99 1.886), GPU 3.432 ms (p95 5.026, p99 5.564, d-0.003), gap 4.82 ms (p95 5.81), n=3260, draws 893, setpass 359
    cost +detail     : main-work 3.001 ms (p95 4.251, p99 4.768, d+0.071), render 1.355 ms (p95 1.902, p99 2.103), GPU 3.518 ms (p95 5.242, p99 5.675, d+0.086), gap 4.97 ms (p95 6.01), n=3155, draws 929, setpass 393
== cost-c2-genk00-native: status 0 stamp 20261221-073315-1842089
ffx flora set: /map/genk/genk00/: moonflow native: 0 water + 943 bank donor(s) (366 one-off or far piece(s) left out, 0 ashore) -> 0 water + 707 bank cop(ies) (302 refused off level ground, 0 off open water), 32 draw(s), 1684 triangle(s), worker 57.2 ms
  cost (8 s x2 rounds/phase, uncapped, 1861x1024; plants=23, blades=6887, cover=1776, moss=30m, bushes=0, underwater=0, detail=2674, path=0m, joints=0, vines=402, heroes=0, moonflow=707):
    cost off         : main-work 2.567 ms (p95 3.629, p99 3.976, d0.000), render 0.810 ms (p95 1.087, p99 1.395), GPU 2.941 ms (p95 4.203, p99 4.228, d0.000), gap 4.21 ms (p95 5.03), n=3743, draws 656, setpass 258
    cost r6          : main-work 2.813 ms (p95 3.902, p99 4.264, d+0.246), render 0.986 ms (p95 1.336, p99 1.677), GPU 3.214 ms (p95 4.619, p99 4.653, d+0.273), gap 4.58 ms (p95 5.47), n=3433, draws 848, setpass 298
    cost +cover      : main-work 2.900 ms (p95 4.050, p99 4.446, d+0.087), render 1.206 ms (p95 1.685, p99 2.030), GPU 3.329 ms (p95 4.689, p99 4.714, d+0.115), gap 4.78 ms (p95 5.72), n=3283, draws 884, setpass 353
    cost +moss       : main-work 2.925 ms (p95 4.052, p99 4.464, d+0.025), render 1.205 ms (p95 1.683, p99 1.956), GPU 3.404 ms (p95 5.010, p99 5.501, d+0.075), gap 4.81 ms (p95 5.71), n=3269, draws 889, setpass 356
    cost +bushes     : main-work 2.898 ms (p95 4.088, p99 4.453, d-0.027), render 1.225 ms (p95 1.685, p99 1.935), GPU 3.417 ms (p95 5.020, p99 5.499, d+0.013), gap 4.83 ms (p95 5.75), n=3253, draws 894, setpass 357
    cost +underwater : main-work 2.894 ms (p95 4.031, p99 4.519, d-0.004), render 1.223 ms (p95 1.692, p99 2.005), GPU 3.402 ms (p95 5.005, p99 5.484, d-0.015), gap 4.81 ms (p95 5.73), n=3267, draws 891, setpass 357
    cost +detail     : main-work 2.934 ms (p95 4.124, p99 4.562, d+0.040), render 1.331 ms (p95 1.878, p99 2.100), GPU 3.467 ms (p95 5.139, p99 5.511, d+0.065), gap 4.89 ms (p95 5.77), n=3214, draws 919, setpass 390
    cost +moonflow   : main-work 3.168 ms (p95 4.433, p99 5.102, d+0.234), render 1.575 ms (p95 2.217, p99 2.471), GPU 3.640 ms (p95 5.488, p99 5.734, d+0.174), gap 5.15 ms (p95 6.21), n=3048, draws 979, setpass 454
== cost-c2-genk01-default: status 0 stamp 20261221-071912-1111392
  cost (8 s x2 rounds/phase, uncapped, 1861x1024; plants=30, blades=3637, cover=658, moss=60m, bushes=82, underwater=21705, detail=2479, path=0m, joints=0, vines=369, heroes=0, moonflow=0):
    cost off         : main-work 2.979 ms (p95 6.286, p99 7.067, d0.000), render 1.364 ms (p95 1.710, p99 1.955), GPU 4.473 ms (p95 4.760, p99 4.774, d0.000), gap 7.22 ms (p95 12.06), n=2155, draws 893, setpass 220
    cost r6          : main-work 3.465 ms (p95 6.818, p99 7.513, d+0.486), render 1.429 ms (p95 1.961, p99 2.629), GPU 4.982 ms (p95 5.356, p99 5.383, d+0.509), gap 8.20 ms (p95 13.32), n=1891, draws 1137, setpass 225
    cost +cover      : main-work 3.349 ms (p95 6.519, p99 7.342, d-0.117), render 1.484 ms (p95 2.044, p99 2.533), GPU 4.916 ms (p95 5.404, p99 5.470, d-0.065), gap 7.98 ms (p95 12.52), n=1952, draws 1140, setpass 229
    cost +moss       : main-work 3.564 ms (p95 6.756, p99 7.486, d+0.216), render 1.496 ms (p95 2.117, p99 2.634), GPU 5.747 ms (p95 6.818, p99 7.153, d+0.831), gap 8.85 ms (p95 14.48), n=1747, draws 1142, setpass 238
    cost +bushes     : main-work 3.573 ms (p95 6.822, p99 7.459, d+0.009), render 1.479 ms (p95 1.980, p99 2.496), GPU 5.771 ms (p95 6.863, p99 6.967, d+0.024), gap 8.80 ms (p95 13.73), n=1758, draws 1150, setpass 243
    cost +underwater : main-work 3.690 ms (p95 6.939, p99 7.640, d+0.117), render 1.545 ms (p95 2.089, p99 2.664), GPU 6.014 ms (p95 7.348, p99 7.819, d+0.243), gap 9.12 ms (p95 14.21), n=1695, draws 1150, setpass 250
    cost +detail     : main-work 3.740 ms (p95 6.861, p99 7.736, d+0.050), render 1.545 ms (p95 2.045, p99 2.436), GPU 5.975 ms (p95 7.363, p99 7.630, d-0.039), gap 9.06 ms (p95 13.88), n=1712, draws 1146, setpass 256
== cost-c2-genk01-native: status 0 stamp 20261221-072242-1381515
ffx flora set: /map/genk/genk01/: moonflow native: 465 water + 33 bank donor(s) (331 one-off or far piece(s) left out, 57 ashore) -> 465 water + 25 bank cop(ies) (14 refused off level ground, 8 off open water), 17 draw(s), 1010 triangle(s), worker 87.0 ms
  cost (8 s x2 rounds/phase, uncapped, 1861x1024; plants=30, blades=3637, cover=658, moss=60m, bushes=0, underwater=21705, detail=2479, path=0m, joints=0, vines=369, heroes=0, moonflow=490):
    cost off         : main-work 2.948 ms (p95 6.153, p99 6.916, d0.000), render 1.377 ms (p95 1.726, p99 2.001), GPU 4.482 ms (p95 4.751, p99 4.767, d0.000), gap 7.20 ms (p95 10.89), n=2157, draws 883, setpass 216
    cost r6          : main-work 3.439 ms (p95 6.767, p99 7.393, d+0.490), render 1.421 ms (p95 1.959, p99 2.585), GPU 5.075 ms (p95 5.362, p99 5.375, d+0.593), gap 8.10 ms (p95 11.69), n=1925, draws 1143, setpass 227
    cost +cover      : main-work 3.454 ms (p95 6.735, p99 7.372, d+0.015), render 1.469 ms (p95 1.978, p99 2.524), GPU 5.118 ms (p95 5.403, p99 5.415, d+0.043), gap 8.20 ms (p95 12.03), n=1891, draws 1133, setpass 231
    cost +moss       : main-work 3.359 ms (p95 6.519, p99 7.363, d-0.095), render 1.483 ms (p95 2.100, p99 2.548), GPU 5.331 ms (p95 6.806, p99 6.842, d+0.214), gap 7.91 ms (p95 12.05), n=1958, draws 1140, setpass 239
    cost +bushes     : main-work 3.402 ms (p95 6.535, p99 7.330, d+0.043), render 1.456 ms (p95 2.023, p99 2.436), GPU 5.356 ms (p95 6.816, p99 6.923, d+0.025), gap 8.04 ms (p95 12.81), n=1932, draws 1135, setpass 239
    cost +underwater : main-work 3.446 ms (p95 6.638, p99 7.409, d+0.044), render 1.499 ms (p95 2.053, p99 2.596), GPU 5.541 ms (p95 7.303, p99 7.486, d+0.185), gap 8.23 ms (p95 13.46), n=1881, draws 1152, setpass 245
    cost +detail     : main-work 3.523 ms (p95 6.651, p99 7.503, d+0.077), render 1.533 ms (p95 2.038, p99 2.540), GPU 5.521 ms (p95 7.319, p99 7.417, d-0.020), gap 8.20 ms (p95 13.15), n=1892, draws 1152, setpass 252
    cost +moonflow   : main-work 3.494 ms (p95 6.654, p99 7.521, d-0.028), render 1.654 ms (p95 2.160, p99 2.568), GPU 5.429 ms (p95 7.313, p99 7.357, d-0.091), gap 8.02 ms (p95 12.49), n=1936, draws 1171, setpass 286
COST c2 DONE
```

## Still-water census (all rooms with level water)

| devsave | room | run | foliage line |
|---|---|---|---|
| 62 | /map/bika/bika00/ | status 0 stamp 20261221-061805-3442194 | /map/bika/bika00/ (High, Field): 20 plant part(s), 4064 triangles [Grass 26, Leaf 15, Frond 8], 178 still-water island(s); 0 grassy ground part(s), 0 blade(s), 0 fern(s) + 0 tall-tuft(s) + 0 clover(s), 0 bush(es) + 0 bus |
| 1 | /map/bjyt/bjyt02/ | status 0 stamp 20261221-061805-3442195 | /map/bjyt/bjyt02/ (High, Field): 5 plant part(s), 937 triangles [Leaf 4, Grass 1], 16 still-water island(s); 0 grassy ground part(s), 0 blade(s), 0 fern(s) + 0 tall-tuft(s) + 0 clover(s), 0 bush(es) + 0 bush-fern(s) + 0  |
| 6 | /map/bsil/bsil00/ | status 0 stamp 20261221-061836-3457351 | /map/bsil/bsil00/ (High, Forest): 15 plant part(s), 7471 triangles [Leaf 21, SeaPlant 10, Grass 1], 4 still-water island(s); 1 grassy ground part(s), 0 blade(s), 0 fern(s) + 0 tall-tuft(s) + 0 clover(s), 4 bush(es) + 28  |
| 11 | /map/bsil/bsil01/ | status 0 stamp 20261221-061836-3457352 | /map/bsil/bsil01/ (High, Forest): 15 plant part(s), 7007 triangles [Leaf 20, Frond 1, SeaPlant 10, Grass 1], 7 still-water island(s); 1 grassy ground part(s), 0 blade(s), 0 fern(s) + 0 tall-tuft(s) + 0 clover(s), 4 bush( |
| 73 | /map/bvyt/bvyt09/ | status 0 stamp 20261221-062015-3503839 | /map/bvyt/bvyt09/ (High, Field): 0 plant part(s), 0 triangles [], 0 still-water island(s); 0 grassy ground part(s), 0 blade(s), 0 fern(s) + 0 tall-tuft(s) + 0 clover(s), 0 bush(es) + 0 bush-fern(s) + 0 bush-grass(es), mo |
| 3 | /map/cdsp/cdsp00/ | status 0 stamp 20261221-062015-3503838 | /map/cdsp/cdsp00/ (High, Field): 0 plant part(s), 0 triangles [], 0 still-water island(s); 0 grassy ground part(s), 0 blade(s), 0 fern(s) + 0 tall-tuft(s) + 0 clover(s), 0 bush(es) + 0 bush-fern(s) + 0 bush-grass(es), mo |
| 4 | /map/cdsp/cdsp07/ | status 0 stamp 20261221-062108-3531788 | /map/cdsp/cdsp07/ (High, Field): 6 plant part(s), 3482 triangles [Leaf 6, SeaPlant 3, Frond 2], 0 still-water island(s); 0 grassy ground part(s), 0 blade(s), 0 fern(s) + 0 tall-tuft(s) + 0 clover(s), 0 bush(es) + 0 bush- |
| 99 | /map/dome/dome07/ | status 0 stamp 20261221-062108-3531787 | /map/dome/dome07/ (High, Field): 1 plant part(s), 104 triangles [Leaf 2], 0 still-water island(s); 0 grassy ground part(s), 0 blade(s), 0 fern(s) + 0 tall-tuft(s) + 0 clover(s), 0 bush(es) + 0 bush-fern(s) + 0 bush-grass |
| 44 | /map/kino/kino07/ | status 0 stamp 20261221-062142-3547644 | /map/kino/kino07/ (High, Field): 1 plant part(s), 72 triangles [Leaf 1], 0 still-water island(s); 0 grassy ground part(s), 0 blade(s), 0 fern(s) + 0 tall-tuft(s) + 0 clover(s), 0 bush(es) + 0 bush-fern(s) + 0 bush-grass( |
| 15 | /map/klyt/klyt00/ | status 0 stamp 20261221-062142-3547645 | /map/klyt/klyt00/ (High, Forest): 17 plant part(s), 14223 triangles [Grass 10, Leaf 47], 54 still-water island(s); 0 grassy ground part(s), 0 blade(s), 0 fern(s) + 0 tall-tuft(s) + 0 clover(s), 0 bush(es) + 39 bush-fern( |
| 22 | /map/lchb/lchb02/ | status 124 stamp 20261221-062215-3563725 (selftest ran past 240 s after the foliage line) | /map/lchb/lchb02/ (High, Field): 2 plant part(s), 598 triangles [Leaf 1, Frond 1], 0 still-water island(s); 0 grassy ground part(s), 0 blade(s), 0 fern(s) + 0 tall-tuft(s) + 0 clover(s), 0 bush(es) + 0 bush-fern(s) + 0 b |
| 26 | /map/lchb/lchb04/ | status 0 stamp 20261221-062215-3563724 | /map/lchb/lchb04/ (High, Field): 1 plant part(s), 983 triangles [Leaf 1], 0 still-water island(s); 0 grassy ground part(s), 0 blade(s), 0 fern(s) + 0 tall-tuft(s) + 0 clover(s), 0 bush(es) + 0 bush-fern(s) + 0 bush-grass |
| 61 | /map/maca/maca04/ | status 0 stamp 20261221-062623-3680676 | /map/maca/maca04/ (High, Field): 0 plant part(s), 0 triangles [], 0 still-water island(s); 0 grassy ground part(s), 0 blade(s), 0 fern(s) + 0 tall-tuft(s) + 0 clover(s), 0 bush(es) + 0 bush-fern(s) + 0 bush-grass(es), mo |
| 59 | /map/mcyt/mcyt00/ | status 0 stamp 20261221-062623-3680675 | /map/mcyt/mcyt00/ (High, Field): 0 plant part(s), 0 triangles [], 0 still-water island(s); 0 grassy ground part(s), 0 blade(s), 0 fern(s) + 0 tall-tuft(s) + 0 clover(s), 0 bush(es) + 0 bush-fern(s) + 0 bush-grass(es), mo |
| 57 | /map/mcyt/mcyt02/ | status 0 stamp 20261221-062659-3697144 | /map/mcyt/mcyt02/ (High, Field): 2 plant part(s), 52 triangles [Leaf 2, Frond 1], 0 still-water island(s); 0 grassy ground part(s), 0 blade(s), 0 fern(s) + 0 tall-tuft(s) + 0 clover(s), 0 bush(es) + 0 bush-fern(s) + 0 bu |
| 93 | /map/mtgz/mtgz06/ | status 0 stamp 20261221-062659-3697140 | /map/mtgz/mtgz06/ (High, Field): 0 plant part(s), 0 triangles [], 0 still-water island(s); 0 grassy ground part(s), 0 blade(s), 0 fern(s) + 0 tall-tuft(s) + 0 clover(s), 0 bush(es) + 0 bush-fern(s) + 0 bush-grass(es), mo |
| 109 | /map/sins/sins02/ | status 0 stamp 20261221-063010-3785530 | /map/sins/sins02/ (High, Field): 0 plant part(s), 0 triangles [], 0 still-water island(s); 0 grassy ground part(s), 0 blade(s), 0 fern(s) + 0 tall-tuft(s) + 0 clover(s), 0 bush(es) + 0 bush-fern(s) + 0 bush-grass(es), mo |
| 78 | /map/stbv/stbv01/ | status 0 stamp 20261221-063010-3785531 | /map/stbv/stbv01/ (High, Field): 2 plant part(s), 200 triangles [Leaf 3], 0 still-water island(s); 0 grassy ground part(s), 0 blade(s), 0 fern(s) + 0 tall-tuft(s) + 0 clover(s), 0 bush(es) + 0 bush-fern(s) + 0 bush-grass |
| 103 | /map/zkrn/zkrn01/ | status 0 stamp 20261221-063326-3880674 | /map/zkrn/zkrn01/ (High, Field): 0 plant part(s), 0 triangles [], 0 still-water island(s); 0 grassy ground part(s), 0 blade(s), 0 fern(s) + 0 tall-tuft(s) + 0 clover(s), 0 bush(es) + 0 bush-fern(s) + 0 bush-grass(es), mo |

## Merge with B549 macalania-forest (ffxu-dev 6a7e08b26)

- Merge bd0a80163 takes ffxu-dev after "land lane/macalania-forest". Every conflict was two parallel additions, so
  both sides are kept: in FoliageRuntime.cs the `_moonflow` lines come first, then `_forest` (field, getters,
  new/Dispose/Clear, QueueDraws, BuiltData); in FoliageSelfTest.cs the `+moonflow` phase block comes before
  `+forest`, and each records its phase index as `phases.Length - 1` when appended, so both indices stay right.
  B549's code is otherwise untouched. The Moonflow early return in the region worker does not reach the forest,
  which needs Macalania's Forest look (Macalania still runs the scene classifier).
- `tools/unity.sh check`: FFXU compile ok at bd0a80163 (x-boss).
- Filtered EditMode `FloraMoonflowTests|FloraRegionTests|FoliageSideWorkTests|FoliageRules|Foliage|Flora|FloraForest|ShadowRule`:
  **322/322** at bd0a80163, 0 failed, 0 skipped.
- x-left pictures, player built from bd0a80163 (remote build, synced), Remastered:
  - Moonflow genk01 (devsave 47, jump 105): log `moonflow native: 465 water + 33 bank donor(s) -> 465 water + 25 bank
    cop(ies)`; `runs/merge-genk01/shots/00-map-genk-genk01-{foliage,plants,classic}.png`.
  - Macalania forest mcfr00 (devsave 54, jump 110): log `flora forest: plants 30 added (683 tris, 24 donor(s) of
    286 game crystal plant(s); refused 83), lights 32, wood mats 15`, the same counts as B549's census;
    `runs/merge-mcfr00/shots/00-map-mcfr-mcfr00-{foliage,plants,classic}.png`.

## Checks

- `tools/unity.sh check`: compile ok at 39d28e507 (x-left), at f61f2633a, the ffxu-dev merge (x-boss), and at
  d4464839e (x-boss).
- Filtered EditMode `FloraMoonflowTests|FloraRegionTests|FoliageSideWorkTests|FoliageRules|Foliage|Flora`: 253/253 at 39d28e507 (x-boss, joint-9 hold); 259/259 at 66eae9c3a (x-left); 259/259 at f61f2633a, the ffxu-dev merge (x-boss); **262/262 at d4464839e** (x-boss). 0 failed, 0 skipped.
- Sweep 7 15 27 (x-left, 66eae9c3a player): 3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: 6.893 / 9.224 (0–255).
- Reviews: Opus high (REVIEW.md, land with follow-ups; findings 1-3 fixed in 098875d87); Opus medium re-review of
  098875d87 (land with follow-ups; sunken-pad depth fixed in 39d28e507, boundary test, README); Opus medium review
  r4 of 66eae9c3a + the merge (REVIEW-r4.md: land with follow-ups; findings 2 and 4 fixed in d4464839e, 1 and 3
  below).

## Follow-ups

- Reed depth (review 4) and distance fade (review 6).
- Review r4 finding 1: Moonflow rooms no longer rebuild their flora when a hidden rock, soil or mound part appears
  later (the old trigger came only from an empty crystal set). Accepted for now: today's look never had that trigger
  either, and no Moonflow room in the census hides such parts. If one does, add a Moonflow bank-ground test at
  `RawRelevant` (FoliageRuntime.cs ~3480) that does not need SceneKinds.
- Review r4 finding 3 (nit): in the editor, `WorkerBytes` no longer counts the Moonflow copies' allocations (they run
  on the side worker); players use the process-wide count and are not affected.
- Late plants under today's look in the heavy genk rooms (an existing problem, not this lane's; the lead will add a
  BACKLOG entry). The whole foliage worker runs past the 2.0 s reveal cover, so the room shows without its plants:
  - solo, x-left exclusive: genk09 82-93 frames under today's look (mean 86.8 over 4 runs) and 77-91 under Native (mean 83.3), worker 546-745 ms, no hold because the game
    shows the room uncovered; every other room 0 under both looks.
  - shared box (first census, rooms in parallel): today's look genk01 43 and genk15 52 frames after the 2.0 s
    timeout (holds 2011 ms); genk09 74.
  So two causes: rooms entered without cover get no hold at all (genk09), and heavy rooms (genk01 1374 ms, genk15
  1115 ms worker) run past 2.0 s once the box is busy. The general reveal timeout is not changed here.
