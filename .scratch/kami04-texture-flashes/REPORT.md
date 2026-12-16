ready cb5dd106c

# B479 kami04-texture-flashes: report

## What the flash was

On entering kami04 (Agency Front), one frame showed green and violet bands across the whole view.

- **The draw.** The flash came from the room's mist sheets: draws D0B918 and D0C898, texture `kami04/…/14400_19_0_0_256_128`. Each covers the whole view with 192-352 vertices, normally drawn at alpha 0.004-0.03.
- **Where the bad colours came from.** The sheets lay out new rows inside the same vertex count. Those slots hold leftover memory for an update or two, for example colour (0, 1, 0.13, 1) or (0.75, 1, 0.88, 1).
- **Why it showed.** Build (`AppendPrimitives`) already drops the triangles that use these slots. But `EffectBlend.Begin` kept the slots as the next capture's blend starts. So on the next drawn frame the mist blended from alpha 1 toward its real alpha of about 0.01: one frame of full-view bands.
- **Why a UV test alone was not enough.** Some leftover slots carry in-range UVs, such as (0, -16) and (0.25, 0.25). Their triangle is still never drawn, because another corner is unwritten.
- **How it was found.** The census `fx-all` dump ("start colour alpha > 0.5, own alpha < 0.1") counted 157 such vertex starts in run E (before) and 0 in run F (after).

## Design (the class fix)

The fix is not specific to kami04. It applies to every effect draw and every room entry.

- **New rule.** `GrowthHold.WithholdUndrawn(frame, positions, flags, atOne)` marks every vertex that no primitive Build would draw as `NeverBlend` (flags 0). The vertex then starts at its own place and colour.
- **Same rule as Build.** It mirrors `AppendPrimitives`:
  - the flags check (PointValid, plus ColourSet unless the look ignores vertex colour);
  - `UvSet` for textured looks;
  - the ground-special |y| ≤ 0.1 exception;
  - index bounds against `VisibleVertices`;
  - no degenerate triangles;
  - stride 2 for line lists.
- **Always-1x mix.** With `atOne: true` the rule always needs ColourSet and has no ground exception, the same as `BuildAtOneParts`.
- **Where it runs.**
  - At the end of `EffectBlend.Begin`, after the growth hold. It returns the count it withheld, logged as `UnwrittenWithheld` in the census frame log.
  - In the always-1x mix, on `_atLatest`.
- **What it leaves alone.** Draws with no indices. It is also off under `--keep-unset-colours` and under the new `--fx-blend-unwritten` (the old blend, for before/after runs; documented in docs/dev-tools.md).
- **Why a "would Build draw it" rule.** This is the exact test for "this slot was never on screen". A vertex nobody drew has no earlier picture to blend from, so the rule cannot hide a real movement.
- **Allocation.** One shared `bool[]` that grows when needed. It stays at 0 B per frame in steady state.
- **New census.** `--selftest-room-entry=DIR` (RoomEntryCensus) covers room entries:
  - jump (`SAVE:MAP[:ENT]`) or walk-in (`SAVE>MAP`);
  - per look and speed;
  - 60 fps clips;
  - a 16×9-cell luma grid and a one-frame spike metric: a cell differs from both neighbouring frames by ≥ 12 in the same direction.
- **Census diagnostic.** `CensusDraws` vertex lines now also show each vertex's blend start (`sp=… s=…`).

## Tests that failed first

The 3 tests are in `FxCaptureCostTests`.

1. **First rule (UVs only).** Run against the old code, in `logs/failfirst.xml`: total 3, passed 1, failed 2.
   - `UnwrittenUvSlotsAreNotBlendedFromByTheNextCapture`: "unwritten vertex 24 starts at its own colour, not the leftover. Expected: (0.50, 0.50, 0.50, 0.03) But was: (0.00, 1.00, 0.13, 1.00)"
   - `GroundSpecialFlatVerticesKeepTheirUvException`: "only the raised quad. Expected: 4 But was: 0"
2. **Final rule (drawn primitives).** The new test `LeftoverVerticesWithInRangeUvsInAnUndrawnTriangleAreNotBlendedFrom` failed under the UV-only rule (`.scratch/unity-EditMode.KjhGw1hH.xml`: total 3, passed 2, failed 1):
   - "undrawn vertex 9 starts at its own colour. Expected: (0.43, 0.59, 0.67, 0.00) But was: (0.75, 1.00, 0.88, 1.00)"
   - It passes with `WithholdUndrawn`.
3. **Fixtures fixed.** Two older fixtures blended from vertices that are never drawn. `TheBlendStartsOnTheKeptFlagsEqualTheOldStarts` decoded lines as triangles with no topology, and `OneVertexAndNonQuadDrawsMatchOldPaths` used degenerate {0,0,0} indices. I fixed both fixtures (applied the topology; made the one-vertex draw unindexed). Without the fix the result was 268/270.

## Checks

- `tools/unity.sh check`: `FFXU compile ok`
- `tools/unity.sh test EditMode "FxCaptureCost|DesertSand|EffectDraw|GameFrames|FallingWater|Underwater|EffectAlloc|GroundEffects|AtOne|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`: `testcasecount="270" result="Passed" total="270" passed="270" failed="0" skipped="0"`
- `tools/xleft.sh sweep 7 15 27`: `3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: 6.896 / 9.224 (0–255).` (exit 0)
- Live runs on x-left, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/kami04-texture-flashes`, developer saves only. Every run's log-scan was `0 exception/error line(s)`.

### kami04 reproduction and fix

Each cell is spike frames / largest spike.

| entry | B0 before | J after |
|---|---|---|
| jump 52:256:2 rem ×1 | 3 / 84.7 | 0 |
| jump rem ×1.5 | 5 / 85.8 | 0 |
| jump cla ×1 | 4 / 93.6 | 0 |
| jump cla ×1.5 (the owner's case) | 10 / 184.5 | 1 / 30.0 (see below) |
| walk 53>256 rem ×1 | 5 / 89.8 | 0 |
| walk rem ×1.5 | 5 / 147.5 | 0 |
| walk cla ×1 | 4 / 91.3 | 0 |
| walk cla ×1.5 | 4 / 131.0 | 1 / 33.4 (lightning) |

The two spikes left after the fix are not this bug:

- **Jump cla ×1.5, frame 3.** For two frames the room is drawn at full brightness, then the game's fade-in starts (luma 48 → 15 → 28). It has the same shape before the fix (B0: 48 → 36). This is the entry timing, not a texture.
- **Walk cla ×1.5, frame 82.** A lightning bolt (picture below).

### Census over the class

The rooms are kami00-kami04 plus kino01 (mist), mcfr04 (Macalania mist and twinkles) and bsil05. All runs are ×1.5 jumps, in both looks. H0 is with `--fx-blend-unwritten` (before); H1 is after the fix. Each cell is spike frames / largest spike, with cell_flash in [ ].

| entry | H0 rem | H0 cla | H1 rem | H1 cla |
|---|---|---|---|---|
| kami00 | 1/12.8 [21] | 3/147.5 [227] | 3/100.0 [34] | 6/224.8 [214] |
| kami01 | 0 [88] | 1/21.0 [187] | 0 [123] | 1/67.0 [278] |
| kami03 | 8/28.9 [353] | 9/41.2 [593] | 9/23.0 [345] | 9/34.6 [570] |
| kami04 | 5/87.3 [298] | 7/183.3 [576] | 0 [6] | 1/14.2 [285] |
| kino01 | 0 [57] | 1/39.0 [145] | 0 [60] | 1/53.1 [145] |
| mcfr04 | 1/14.5 [30] | 3/27.7 [136] | 2/18.4 [176] | 4/20.7 [136] |
| bsil05 | 0 | 0 [173] | 0 | 0 [49] |

kami02 (run G, after): 2 spikes, max 16.9.

I looked at every remaining H1 spike I cite. None is a texture flash:

- **kami00 (cla frame 37, rem frame 58).** Lightning bolts in the arch: max 224.8 and 100.0. They also differ between runs because the lightning is random.
- **kami01, kino01 and kami00 cla (frames 2-3).** In Classic the census counts the room as shown from frame 0, so the change from the travel-map card or cover to the room's fade-in is counted as a spike. It covers 116-140 of 144 cells and goes one way only: darker.
- **kami03 (rem frames 32-34).** Rain streaks and the cutscene camera moving. Only 1-6 cells per spike, at 12-23 luma.
- **mcfr04 (cla frame 14).** The twinkle effect on the ground pulsing: one cell, 18.1.

## Pictures and clips looked at

All are in `.scratch/kami04-texture-flashes/pics/`. Clips are stored upside down; these copies are flipped.

- `E-f83-85.jpg`: before the final rule. Frame 84 has the green and white full-view band.
- `F-f83-85.jpg`: after the fix, the same frames. Clean.
- `H1-kami00-cla-f36-38.jpg`: lightning bolt at frame 37.
- `H1-kami00-rem-f57-59.jpg`: lightning bolt at frame 58.
- `H1-s52-kami00-f0-3.jpg` and `H1-s55-kino01-f0-3.jpg`: the load and travel-map card changing to the room's first frame.
- `H1-kami01-cla-f2-4.jpg`: the room's fade-in, frame 3 darker over the whole view.
- `H1-kami03-rem-f32-34.jpg`: rain and camera movement. No bands.
- `H1-mcfr04-cla-f13-15.jpg`: the ground twinkle pulsing.
- `J-jump-cla15-f2-4.jpg`: kami04 jump in Classic ×1.5. Frame 3 is the fade start: the whole view is darker, with no bands.
- `J-walk-cla15-f81-83.jpg`: kami04 walk-in in Classic ×1.5. Frame 82 is lightning.

The clips are in `.scratch/xleft/{B0,H0,H1,J}/clip-*`, 180 frames at 60 fps.

## Follow-ups

1. **Classic entry fade start.** In Classic, a jump entry draws the room at full brightness for 2 frames before the game's fade-in begins (kami04 and kami01, both before and after this lane). This is a different class from the mist flash and belongs to the entry and cover timing (LoadingScreen / WarpWait). Worth a check whether the cover should hold until the fade's first update.
2. **Census "shown" in Classic.** `RoomEntryCensus` treats Classic as shown from frame 0, so the card-to-room change counts as a spike. Starting the spike window after `cover` clears would remove that noise.
3. **Lightning.** In the Thunder Plains the census cannot tell lightning from a flash without pictures. A lightning-aware filter, or a frame-wide "all cells brighter" exclusion, would make the metric usable unattended there.
4. **Diagnostic line.** The `sp=… s=…` blend-start fields in `CensusDraws` are kept. They are cheap and only used by the census.

## Owner check

Load a Thunder Plains save and enter Agency Front (kami04) from the plains (map 263, entrance 2). Use both looks at ×1.5, and once at ×1. The first second inside should show no full-screen green or violet bands; only the usual mist and lightning. Do the same entering kami00-kami03: those rooms use the same kind of mist sheets and now take the same rule. If you still see one bright frame on entering in Classic, say whether it looks like the whole room flashing bright before it fades in (follow-up 1) or like coloured bands (this bug).
