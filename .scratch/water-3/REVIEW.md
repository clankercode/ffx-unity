review water-3: land with follow-ups
c437c96d

# Review of lane B142 water-3 (Opus, independent)

Reviewed `lane/water-3` at code commit 642821b2 and the report commit e908cb10. I merged `ffxu-dev` (f5e8d655) and
made one fix (c437c96d). Every check below ran at c437c96d.

## Findings and fixes

1. **Fixed (c437c96d): the strips lost all their movement.** The lane stopped `ScrollOf` scrolling `Part.Strip`,
   which is right: strip UVs pick a sprite on a 256×128 atlas, and scrolling them slid into the next sprite. But
   the shader's shimmer ran only on clamped sheets (`address > 2.5`). Besaid's strips are wrap-addressed, so they
   lost their scroll and got nothing back. Between flipbook frames they now stood still. The shimmer now also runs on
   `part == 1` (strips). Clamped sheets are unchanged, and nothing reaches Classic, which never draws this shader.
   README Pass 0 is updated to match.
2. **No bug: Classic stays exact.** Every falling-water change is behind `FallingWaterRuntime.Hides` (Remastered and
   On). `EffectDrawView.Build` gives `FallingWaterShapes` its draws only then, so the empty-frame loop and the strip
   scroll never touch what Classic draws or when. Every sea change is in `FfxuWater` under the `FFXU_WATER_CLEAR`
   keyword. The self-test's "classic after the mirror" diff is 0.00%, and the sweep is 3/3 exact.
3. **No bug: falling-water timing.** An empty frame on a silent update gives the 8-frame loop the game's own duty
   cycle, so the mean picture matches the game's average light. Before, it showed only the drawn frames, too bright.
   The loop is drawn at 1/8 each every frame, so it never steps or blinks at any frame rate. The water clock held
   1.000–1.001 s/s at x1/x2/x4, with the largest frame step 10.9–13.3 ms. Held still: PASS. Switch: PASS.
4. **No bug: strip scroll-off is right in every room.** `FallingWaterRules.Effects` lists falls only in Besaid
   (`bsil05`, `bsil05_a`). The lane R10 survey found no falling-water effects or geometry in Kilika, Macalania,
   Mushroom Rock or Gagazet (README table), so the change reaches Besaid only. Any later room is added by id with its
   part, and strips there have the same atlas layout.
5. **No bug: sea maths.**
   - Every divide is guarded: `max(…, 1e-4)` or similar on fog range, fade distance and feather width.
   - `FeatheredBounds` uses a finite sentinel (`OpenBound = 1e6`) for open sides, so zero-size bounds and a room
     with only non-level water don't divide by zero. A camera inside the bounds is fine too: the fade depends on
     the fragment, not the camera.
   - With fog off, `FogFactor` returns 0 and the sea keeps its colour. Underwater, reflections stay off.
   - `RoughFresnel` is Schlick on the wave normal, capped at `maxReflect` (balanced .56), so (1-R)² can't go below
     about .19. That cap is what stopped clouds replacing the blue.
   - No per-frame allocations: `SeaTuning` is a readonly struct.
   - The three globals (`_FfxuWaterSea`, `_FfxuWaterBounds`, `_FfxuWaterSeaExtra`) are set every frame in
     `WaterRuntime.Sync` → `SetGlobals`. As globals they reach every water material (seas, lakes, Macalania ice,
     underwater rooms). `ClearRoom` resets the bounds on a room change.
   - `--water-sea=balanced|deep|bright` goes through `ParseSea`. An unknown value gives null, which falls back to
     balanced.
   - No Settings row is needed: it is a gallery and command-line tuning flag until the owner picks a look.

## Checks

| Check | Result |
| --- | --- |
| `tools/unity.sh check` | exit 0, twice (before and after the fix) |
| `tools/unity.sh test EditMode "Water\|FallingWater"` | 67/67 passed |
| `--selftest-water`, Q-35 (owner save copy), x-boss hidden | PASS: switch and F7, mirror drawn x1 205/205, x2 239/239, x4 240/240, visibility; log-scan 0 errors |
| `--selftest-falling-water`, bsil05 (devsave 11), x-boss hidden | PASS: 53 shapes, 11,333 sheet triangles, 22 mist puffs; switch, held, x1/x2/x4 1.001/1.001/1.000 s/s |
| `tools/xleft.sh sweep 7 15 27` | 3/3 PASS, 3/3 exact map/update; median / worst mean RGB difference 6.897 / 9.171 |
| Stills: Q-35, bsil00 (two cameras), lchb01, x-left | self-test PASS each; log-scan 0 errors |

**Cost:** x-left `--exclusive`, Q-35, 1861×1024 Vulkan, about 950 frames per option. All times are ms, given as
mean / p95 / p99.

| Option | Main work | Render | GPU |
| --- | --- | --- | --- |
| Classic (1st) | 2.312 / 5.053 / 5.453 | 1.029 / 1.467 / 1.558 | 3.985 / 4.002 / 4.008 |
| Classic (2nd) | 2.234 / 5.035 / 5.367 | 1.081 / 1.470 / 1.577 | 4.035 / 4.054 / 4.062 |
| planar High | 2.650 / 5.468 / 5.837 | 1.289 / 1.743 / 1.877 | 3.999 / 4.036 / 4.044 |
| planar Strong | 2.606 / 5.302 / 5.947 | 1.306 / 1.800 / 1.899 | 4.028 / 4.057 / 4.064 |

- planar High against Classic: main thread about +0.38 ms and render thread about +0.23 ms. The mirror call is
  0.586 ms. This is within the lane's +0.66 ms main.
- GPU reads about 4.00 ms in every option, Classic included. It looks paced (a 250 Hz cap or a timer floor) rather
  than measured. So the lane's +0.38–0.53 ms GPU figure is neither confirmed nor ruled out here (follow-up 1).
- The time between frames, for comparison only: 4.03–4.07 ms for Classic, 4.23 ms for High.

## Per sea, next to Classic

- **Q-35 (owner save):** reads as sea. The strip keeps Classic's deep blue instead of flat white cloud, and the
  Remastered falls show no white cloud blobs.
- **bsil00 (Besaid beach, cameras over the lagoon and along the shore):** reads as sea. It keeps the turquoise
  lagoon and the coral under it, and adds wave ripple and a soft sky reflection. There is no hard wall at the
  sheet's edge or at the horizon, and the shore foam stays.
- **lchb01 (Luca dock, not tested by the lane):** reads as sea. It is blue to the horizon with fine ripples. The near water is paler and greyer than
  Classic's deep blue, because the balanced sky reflection is stronger over the open bay; the deep look may suit
  open seas better (follow-up 2). Self-test PASS.

## Housekeeping

- **Owner save copies.** On both boxes I copied `ffx_001` only to
  `/data/shared/ffxu-runs/water-3-review/owner/` and deleted it there when done.
- **One slip, cleaned up.** My first copy used `$(tools/xleft.sh dir)`, which prints `host:path`. That made two
  stray folders: `./x-boss:/…` in this worktree and `~/x-left:/…` on x-left. I deleted both straight away. They
  were never tracked or committed (the privacy check ran clean).
- Run folders on both boxes are cleaned with `tools/xleft.sh clean --all`.
- `ffxu-dev` moved since my merge (graph-mouse, text-wrap: 22 files, no water or falling-water file). `git
  merge-tree` shows a clean merge, so I didn't re-merge after the checks.
- No pictures are committed. They are in `.scratch/water-3/review/pics/`.

## Follow-ups

1. Measure the sea's GPU cost unpaced: uncapped, with vsync and the frame cap off. Every option read 4.00 ms here.
2. When the owner picks a sea look (balanced, deep or bright) in `~/served-html/ffxu/water-3/`, make it the default.
   The Luca bay looks paler than Classic under balanced, so add `lchb01` to the gallery for the pick.
   It still needs no Settings row unless the owner wants to switch it in game.
3. If falls are found in more rooms later (Kilika, Macalania, Gagazet), list them by id with their part. The strip
   scroll-off and shimmer apply to them unchanged.
