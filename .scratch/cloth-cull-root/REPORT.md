ready b4bffde0

# B218 cloth-cull-root: REPORT

## Cause (with log evidence)

The Free census counted `w012#17 m1p0 off screen` because the cull and the census asked "is this root in B35's padded
box?" about two different roots:

- The **cull** (ClothView, B194) saved each character's root in the fallback list **when the list was built**. The
  list is rebuilt only on a fresh decode, a `rebuild` or a `_retry`. The Free camera holds the game after one
  update, so no decode comes and the saved root is the one from the update's **first drawn frame (alpha 0.088)**, for
  the whole hold.
- The **census** tested the root drawn **this frame** (alpha 1.000), against the frustum the cull had used the frame
  before (the self-test coroutine runs before LateUpdate, where the cloth ticks).

Failing run diag2-1 (`logs/20261210-150312-3503946.log.gz`; key lines in `diag2-1-evidence.txt`, from a reverted
per-frame diagnostic build):

- Free census frame 1237 onwards, w012#17 m1p0.
- Census root (357.36, 25.23, -372.31), alpha 1.000: **in** the padded box.
- Cull root (357.47, 25.63, -372.52), saved at **frame 911, alpha 0.088**: **out** of the box. 0.47 units apart, the
  walker standing right on the box edge.
- Decode count 387 all through (no update: the game is held). Frustum used: the previous frame's.
- "free: diag B218: 2185 character-frames compared, 36 disagree" → census 475 of 511 → FAIL. Third in the same run: 0
  disagree (max distance 1.96): Third keeps updating, so the saved root is fresh.

So it was **neither a re-entry nor a cut**. It was a stale saved root for the whole Free hold, plus the census testing
a different frame's frustum. It shows only when a character's root sits within ~0.5 units of the box edge during the
hold. That is why it flaked (1 in 6 here, 3 in 7 for the reviewer).

## Fix (the class, not the census)

One per-frame decision, made once by the cull and read by everyone:

- `unity/FFXUnity/Assets/FFXU/Runtime/Effects/ClothView.cs`
  - :305: `FallbackSlot` keeps the actor **slot**, no saved root.
  - :674: `DecideOffScreen(view, cull, frame)` runs every frame, after the frustum is built. For each slot it tests
    the root **drawn this frame** (`view.Actors()`) against **this frame's** padded box.
  - :686: the cull reads that decision (`OffScreenNow(entry.Slot)`).
  - :826-867: `DecideOffScreen`, `DecideSlots`, `DecideOffScreenForTest`, `OffScreenNow`, and
    `SkipsOffScreen(slot, frame)`, which answers only for the frame that was decided, so a reader can't use a stale
    answer. Forced characters and slots with no C# cloth are never culled.
  - :374, :387, :808 (`_builtWithFallback`): the list also rebuilds when `ClothFallback.Enabled` is switched. Without
    this, the cost passes in Free (game held) kept the empty list built while the fallback was off, and the "on" passes
    measured 0 C# surfaces.
- `unity/FFXUnity/Assets/FFXU/Runtime/SelfTests/HdSleevesSelfTest.cs`
  - :398: the census counts at `WaitForEndOfFrame`, after the cloth stepped with this frame's camera and roots.
  - :486: the census skips a character only when `Cloth.SkipsOffScreen(slot, Time.frameCount)` says so. That is the
    cull's own decision, with no second box test. The B208 "census miss" diagnostic is kept.
  - :467-475: a shown surface drawn in its bind pose is named once per surface and state (model#slot, surface, drawn,
    base, fallback state, census frame, cut, alpha). This is a diagnostic for the follow-up below.
  - :537-572: `--sleeves-cost-camera=free` measures the Free camera. It enters through Third and settles 2 s so the
    list is built, then turns 30° every 0.6 s as the census does.
- `unity/FFXUnity/Assets/FFXU/Runtime/Effects/README.md:31`: the "Off screen (B194, B218)" paragraph.
- `unity/FFXUnity/Assets/FFXU/Tests/EditMode/ClothCullTests.cs` (+ .meta): new tests.

## Census: before and after (x-left, 3440×1440, devsave 44 kino07, Third then Free; `census-summary.txt`)

| Build | Runs | Pass | Free culled driven | Third bind pose |
|---|---|---|---|---|
| before (B208 cull + diagnostics) | 6 | 5 | diag2-1: 475 of 511 (FAIL) | 0 in all |
| fix 4809688e | 10 | **10** | all n of n | 0 in all |
| eb0e2d8d (+ rebuild on switch) | 10 | 8 | all n of n | **27** in final-7 and final-8 |
| eb0e2d8d rerun, loaded | 6 + 12 | **18** | all n of n | 0 in all |
| HEAD db329cdc (+ bind-pose names) | 10 | **10** | all n of n | 0 in all |

Since the fix, **Free has passed in all 54 runs**, with every culled character driven.

**Not fixed: the Third bind-pose case (follow-up).** final-7 and final-8 (`logs/20261210-161932-1858901.log.gz`,
`...161937-1861412.log.gz`) failed "third: no shown character's cloth in its bind pose (27)". This is a different
check (Third, shown characters, not culling).

- 27 is about every shown cloth surface for one or two frames.
- Those two runs were the two slowest Third censuses of all 55 logs (156 and 161 frames, against ~430 normally). The
  next slowest, 168, passed.
- The battle-map import and the c008→c108 retarget land at the same log position in passing and failing runs, so
  they are not the cause.
- It did not recur in 28 later runs, including slow ones (188-286 Third frames).
- The code it runs through is unchanged from the 10/10 fix set. The `_builtWithFallback` rebuild can't fire during a
  census, because `Enabled` doesn't change there.
- B194/B208's 44 earlier cloth-on census lines all had 0.
- Likely cause: a frame where the game's cloth frame is late (`cur == null`) or unmatched, which sets base 0 for all
  surfaces. Not proven. The HEAD diagnostic names the surface, base, fallback state, cut and alpha the next time it
  happens.

## Cost (x-left `--exclusive`, kino07 Free turning camera, 1861×1024 Vulkan, 5 party, 5 C# surfaces / 558 free slots when on)

Main = main-thread work (minus sleeps and waits), mean (p95), in ms. GC was 2 B/frame in the on passes, as before.

| Pass | Before main | Before render | Before GPU | Before cloth tick | After main | After render | After GPU | After cloth tick |
|---|---|---|---|---|---|---|---|---|
| off-1 | 3.377 (4.121) | 0.907 (1.241) | 3.189 (3.959) | 0.002 | 2.964 (3.419) | 0.932 (1.171) | 3.018 (3.930) | 0.001 |
| on-1 | 3.610 (4.407) | 0.911 (1.239) | 3.341 (4.002) | 0.206 (0.426) | 3.198 (3.696) | 0.933 (1.179) | 3.188 (3.980) | 0.193 (0.403) |
| off-2 | 3.110 (3.684) | 0.932 (1.201) | 3.101 (3.945) | | 3.015 (3.477) | 0.917 (1.165) | 3.033 (3.937) | 0.001 |
| on-2 | 3.207 (3.724) | 0.932 (1.162) | 3.200 (3.982) | 0.190 (0.398) | 3.214 (3.726) | 0.928 (1.175) | 3.183 (3.977) | 0.192 (0.398) |

- **Before** (B208 cull, with the rebuild and cost-camera changes added so Free could be measured;
  `logs/20261210-154504-652690.log.gz`). GPU during the run: others 0.5% on average, 1.1% at most (gnome-shell), over
  34 samples; GPU busy 58%; box CPU 29% on average, 42% at most.
- **After** (eb0e2d8d; `logs/20261210-155728-1080135.log.gz`). GPU during the run: others 0.5% on average, 1.3% at
  most (gnome-shell), over 34 samples; GPU busy 58%; box CPU 17% on average, 30% at most.

The C# cloth costs the same: tick 0.19-0.21 ms on, on-minus-off main +0.2 ms in both. The per-frame decision costs
nothing measurable. B194's off-screen saving holds: tick 0.001-0.002 ms with nothing on screen.

Re-entry still behaves like a cut. The orbit lines after the fix:

- Third: 25 re-entries, peak stretch 1.42-1.47 in the frame back on screen.
- Free: 38 re-entries, 1.41-1.46.
- Limits are 1.5 in the frame back on screen and 3 while orbiting. No wild slot.

## Files changed (lane vs ffxu-dev)

- `unity/FFXUnity/Assets/FFXU/Runtime/Effects/ClothView.cs` (+73/-17: per-frame off-screen decision; rebuild on switch)
- `unity/FFXUnity/Assets/FFXU/Runtime/SelfTests/HdSleevesSelfTest.cs` (+53/-9: end-of-frame census reading the cull's decision;
  bind-pose names; Free cost camera)
- `unity/FFXUnity/Assets/FFXU/Runtime/Effects/README.md`
- `unity/FFXUnity/Assets/FFXU/Tests/EditMode/ClothCullTests.cs` + `.meta` (new)

## Tests

- **EditMode `ClothCullTests`** 2/2:
  - `TheCullAndTheCensusAgreeEveryFrameAsARootCrossesTheBoxEdge`: a walker crosses the padded box's edge between two
    updates, then the game holds for 30 frames. On every frame the cull's answer equals the drawn root's box test,
    and the other frame's question gets no answer. It also shows that a root saved at the update (B194's rule)
    disagrees for the whole hold.
  - `AForcedCharacterAndAStrangerAreNeverCulled`.
- **`tools/unity.sh check`** on the merged HEAD b4bffde0: FFXU compile ok (`check-final.log`).
- **`FFXU_HD_CENSUS_DIR=... tools/unity.sh test EditMode "Cloth|ClothFallback|ClothView|ModelDetail|Hair|CameraModes"`**
  on b4bffde0: **86/86 passed** (`logs/editmode-merged.xml`).
- **Census** Free and Third, 3440×1440 on x-left, 10 runs on HEAD: **10/10 PASS** (table above; `census.sh`).
- **`tools/xleft.sh sweep 7 15 27`**: 3/3 exact map/update matches, mean RGB 9.261 / 6.891 / 6.681 (`sweep.log`).

## Owner check

Nothing to try: the change affects which off-screen characters' cloth is stepped, and is invisible when right.
