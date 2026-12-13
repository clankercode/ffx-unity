land with follow-ups
reviewed head 1a64578df

# B302 x2-models: review (Opus, high)

Lane head when the review started: d90ffc1e2 (agy, Gemini 4 Neon). Gates, live runs and the sweep ran on e6b4062ad
(lane + 5 review commits + ffxu-dev at B299). 1a64578df only adds a later ffxu-dev merge that touches nothing but
tools and docs (B308 x-boss FIFO queue).

## Findings

1. **Archive (item 1): OK.**
   - `FFX2_Data.vbf` is opened only by `File::open` in `ffx-import`, lazily, read-only.
   - Nothing copies it, caches it to disk or writes beside it.
   - `has_x2_archive()` is `!x2_disabled_by_env() && is_file()`. `FFXU_DISABLE_X2_ARCHIVE` / `--no-x2-data`
     short-circuit before any stat.
   - With both swaps off (the default), `ResolveModel` returns before any archive query, so nothing calls native per
     frame.
   - **Fixed (b6ca26dd8):** with a swap on and no archive, every resolve (several per actor per frame) went to native
     for an env read plus a file stat. A miss is now re-checked at most once a second, so dropping the file in still
     works live.
2. **Swap (item 2): OK after two fixes.**
   - c002/c007 (and c102/c107) swap only for the default outfits; every story outfit resolves to itself.
   - Nodes are keyed by `PoolKey` (game + visual model), so an F7, Settings or room change claims a fresh node. The old
     node is never reused for another model.
   - Live on x-boss (devsave 105), all with no exceptions in the logs:
     - field hiku08, both swaps, Remastered and Classic;
     - battle 34,0,0, both swaps, both looks: `x2_c001` / `x2_c026` retargeted, staff on `Weapon.R` 0.28 units from the
       game's place.
   - The lane's leak run covers 20 rooms with F7 and live swaps.
   - **Fixed (f1bcd1ce4):** the outfit resolve allocated per call (`Trim().ToLowerInvariant()`, 19 allocations in four
     resolves). It now compares in place, and a test pins zero allocations.
   - **Fixed (8f83e52e4):** with the archive present but an x2 import failing, Yuna or Rikku was never drawn. The
     failed model is now marked and the resolver falls back to the FFX model.
3. **Shared cloth (item 3): OK.**
   - The drape and body capsules run only when `Spec.DrapeWithGravity` is set, which only `AttachX2Canonical` sets.
   - For FFX cloth, `targetDir == restWorldDir` as before.
   - Pictures with the option off, lane base vs head (x-left, c006 Auron, same held frame): c006 body 0.03/255 mean
     difference, full frame 0.0/255. Pictures are in `review/cloth/`.
4. **Cost (item 4).**
   - The replacement cloth tick ran after `pose/actors_total` closed, so its cost had no name. **Fixed (bd3673bc7):**
     it now has its own probe, `pose/cloth`.
   - Draped chains read about 20 `Transform.position` values per link per frame. **Fixed (8cd7e3578):** the body bones
     are read once per tick, only when a chain drapes; FFX cloth takes no snapshot.
   - The swap's own spans (`pose/retarget`, `pose/cloth`, `pose/*`) allocate 0 B per frame (`--probe-alloc`).
   - With both swaps off, nothing runs and the sweep is exact.
5. **Weapons (item 5): OK.**
   - `ShouldHideHeldProp(holderVisualModel, parentBone)` hides element 8 only when the holder's *visual* model is
     `x2_c026` / `x2_c202`.
   - The visual model comes from the PoolKey node, so after switching back the FFX c007 node holds her claw again.
   - The decision is keyed on the model, never on a name. Yuna keeps her staff, and Rikku's targe (`Item.L`) stays.
6. **Tests (item 6).**
   - Each review fix has a test that went red without its change.
   - Mutation of lane code: widening `ShouldHideHeldProp`'s `parentBone == 8` to `>= 0` (hide every held prop) failed
     the lane's `X2OutfitsResolveInBothLooksAndFallBackForSpecialOutfitsOrMissingArchive` (ModelDetailTests 28/29).
   - Mutation of my new test: dropping the snapshot call failed `ClothChainDrapeFollowsTheBodyEachTick` (chain tilt
     0.57 units).

## Fixes (one commit each, each with a test)

| Commit | Fix | Test |
| --- | --- | --- |
| f1bcd1ce4 | outfit resolve no longer allocates per frame | `X2SwapResolvesEveryFrameWithoutAllocating` |
| 8f83e52e4 | failed FFX-2 import falls back to the FFX model | `X2ModelThatFailsToImportFallsBackToTheFfxModel` |
| b6ca26dd8 | missing archive re-probed at most once a second | `MissingX2ArchiveIsNotProbedEveryResolve` |
| bd3673bc7 | `pose/cloth` probe for the replacement cloth tick | (bench marker; no behaviour change) |
| 8cd7e3578 | drape body bones read once per tick | `ClothChainDrapeFollowsTheBodyEachTick` |

## Checks (on e6b4062ad)

- `tools/native.sh clippy`: clean.
- `tools/native.sh test`: 710 passed, 0 failed, 4 ignored.
- `tools/native.sh build linux` + `install-unity`: ok.
- `tools/unity.sh check`: ok.
- `tools/unity.sh test EditMode "ModelDetail|NativeExports|Cloth|PartyPicker|ReserveIdle|Portrait|OptionsPanel|AnimReaders"`:
  267 total, 260 passed, 0 failed, 7 skipped.
- Sweep `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/x2-models-review tools/xleft.sh sweep 7 15 27`: 3/3 PASS, 3 exact
  map/update matches, all within 12/255 (median 6.888, worst 9.263).
- Live x-boss (hidden): field hiku08 and battle 34,0,0 (devsave 105), both swaps, both looks. Pictures looked at,
  in `review/live/`.
- Cloth before/after with the option off: `review/cloth/` (0.03/255 and 0.0/255).

## Cost (x-boss, hidden, battle 34,0,0 devsave 105, main-thread work = main_work)

| | lane report | review: before fixes | review: after fixes |
| --- | --- | --- | --- |
| battle, swaps on vs off (mean / p95) | +0.91 / +1.56 | +0.92 / +1.47 | pair A +0.15 / −0.13; pair B +0.73 / +1.50 |
| `pose/cloth` (swaps on) | (unnamed) | 0.084 ms | 0.062 / 0.072 ms |
| `pose/retarget` (swaps on) | (unnamed) | ~0.02 ms | 0.020 ms |
| swap spans' GC | — | per-call alloc in resolve | 0 B / frame |
| field hiku08, swaps on vs off (mean) | +0.51 | +0.34 after f1bcd1ce4 | — |
| swaps off | — | 0 (no calls) | 0 (sweep exact) |

The named per-frame CPU work of the swap (retarget + cloth + pose) is about 0.1 ms. The rest of the battle difference
measured in the lane's run sat in `LateUpdate` (+0.49) and `FinishFrameRendering` (+0.24): skinning and drawing two
denser models. x-boss is a shared box, and two back-to-back pairs on the same head gave +0.15 and +0.73. Only x-boss
has the archive, so a quiet `--exclusive` A/B on x-left isn't possible.

## Follow-ups

1. Battle GC with swaps on is +0.1-0.26 KB/frame. `--probe-alloc` puts it in the effects spans: `fx.blend-begin`
   allocates 128 B/frame with swaps off and 202 with them on, and `fx.tick` 192 vs 269. It is not in any swap code. The
   effects path allocating every frame predates this lane and is worth its own look.
2. A quiet A/B cost on a box with the archive, to separate the swap's render cost from x-boss noise.
3. The model-detail self-test's close-ups frame poorly in hiku08 (camera framing, not the models).
4. The battle model-detail self-test needs `--devsave=105` with `--battle=34,0,0`; without it the run times out at the
   title. Worth a line in dev-tools.md.

## Owner check

1. With `FFX2_Data.vbf` beside `FFX_Data.vbf`, open Esc › Settings › Graphics › Character models and set Yuna and/or
   Rikku to FFX-2. They swap live, with no restart.
2. In a field room, stand still, then run. Press F7 a few times. Rikku's scarf tails and Yuna's braid and half-skirt
   should hang down and swing without poking into the body.
3. In a battle with both, Yuna holds her FFX staff and Rikku wears her targe with no claw over her sleeve. CTB
   portraits, the Party swap list and the Triangle menu's Party Picker / Status / Equipment show the FFX-2 models.
4. Set both back to FFX. Rikku's claw is back in battle, and nothing of the FFX-2 models stays on screen.
5. Story outfits (Rikku's diving suit on the salvage ship) keep their FFX model. Without the archive, or with
   `--no-x2-data`, both rows are greyed with "FFX-2 data not found".
