land
reviewed head 0b220ca78

# Review: B382 party-chooser-poses

Independent review and fixes on `lane/party-chooser-poses` starting from implementer head `f5a315b42` (review prompt `cb97a87b2`), merged cleanly with `ffxu-dev` (`a67aecf83`) at `6ecf256ef`.

## Findings & fixes

1. **Duplicated retarget math & edge-case hazards in `RetargetClipPose` — fixed in `349ef0261`**
   - **Finding:** `RetargetClipPose` duplicated canonical rig construction (`StateView3D.AttachX2Canonical`), per-bone canonical/aim-slot/unmapped/follower retarget math (`RetargetJob.Execute`), and relative socket framing (`RetargetState.RelativePose`), creating a second copy that could drift from live retargeting. In addition, `RetargetClipPose.Evaluate` treated children of missing clip-track parents as world roots (writing bad positions when `clip.Bones` had fewer tracks than the skeleton), did not guard against NaN/Infinity/zero-quaternion/zero-axis-scale clip samples, could reuse stale `_viaCache` entries when a bone fell out of a shorter clip, and did not guard missing/destroyed transforms.
   - **Fix (`349ef0261`, `lane(party-chooser-poses): share live retarget math and harden clip pose`):** Extracted shared `RetargetRig.TryBuildCanonical`, Burst-compatible static `RetargetJob.SolveMappedBone` / `SolveUnmappedBone` / `SolveFollowerBone` / `ToLocalPose`, and `internal static RetargetState.RelativePose`, used by both live `StateView3D`/`RetargetJob` and `RetargetClipPose`. Hardened `Evaluate` and `TryElementFrame` against shorter clips, missing parents, NaN/zero-quat/zero-scale samples, stale `_viaCache`, and destroyed transforms; verified 0 B steady-state GC via `AllocCounter`.
   - **TDD test:** `ReserveIdleTests.RetargetClipPoseHandlesMissingBonesFewerTracksNaNStaleViaAndZeroGc` (failed before: `Expected < 0.01f, But was 80.0f` on missing parent; passed after).

2. **Stale hover mark on direct slot transfer & stale reserve holder cache on mid-battle toggle — fixed in `785fa78d3`**
   - **Finding:** `PartyPickerView.Hover(slot, true)` did not clear the previous `_hover` slot's `Mark.Hover` if pointer hover moved directly from slot A to slot B without an intervening leave event, and switching to `PickerMode.Page` (`MemberStrip`) did not reset `_modelsLayer`. In `StateView3D`, swapping a reserve actor's `PoolKey` (e.g. toggling FFX-2 models live mid-battle) cleared `_reserveRestApplied`/`_reserveClips` but left stale entries in `_reserveHolderCache`.
   - **Fix (`785fa78d3`, `lane(party-chooser-poses): clear stale hover mark and reserve holder cache`):** Cleared previous `_hover`'s `Mark.Hover` on direct transfer, called `_modelsLayer.Reset()` on `PickerMode.Page`, and extracted `StateView3D.ClearReserveSlot(ushort)` so `_reserveHolderCache` always clears alongside `_reserveRestApplied`/`_reserveClips`.
   - **TDD test:** `PartyPickerTests.DirectHoverTransferClearsPreviousHoverMarkAndEnsembleLayerPreservesHitAreas` (failed before: `Expected None, But was Hover`; passed after).

3. **Per-frame GC (`320–512 B/frame`) inside `PartyPickerStage.Tick` — fixed in `5436d95ae`**
   - **Finding:** Profiling `PartyPickerView.Render`/`Pump` revealed `picker-own 320.0 B/frame` with FFX-2 ON (`x-boss`, 5 non-X2 members) and `picker-own 512.0 B/frame` with FFX-2 OFF (`x-left`, 7 FFX members) — exact multiples of 64 B/call. `RenderCore`, `Layout()`, `PickerEnsembleLayer.Sync()`, and `RetargetClipPose.Evaluate()` all allocated `0.0 B/frame`; the entire allocation came from pre-existing `StateView3D.BoneDriver.ElementTransform(int)` calling Unity's `Transform.name` getter (64 B/call marshalled string) on every animated frame via `PartyPickerStage.PoseGear` (and `ReserveGearStage.Place`).
   - **Fix (`5436d95ae`, `lane(party-chooser-poses): pre-index bone elements for zero-GC lookup`):** Pre-indexed `_elementTransforms` once in `BoneDriver`'s constructor (preserving primary `SkeletonNode_N` precedence over numbered copies) so `ElementTransform` is O(1) and 0 B GC. Dropped `picker-own` from `320–512 B/frame` to **`0.0 B/frame`** in all modes (`x-boss` open total GC `607 → 296 B/frame` FFX-2 ON, `287 B/frame` FFX-2 OFF; `x-left` open total GC `807 → 296 B/frame`).
   - **TDD test:** `PartyPickerTests.BoneDriverElementTransformPrefersPrimaryAndAllocatesZeroBytes` (failed before: `Expected 0, But was 3840` over 20 lookups; passed after).

4. **GameObject leak (`+580 GOs/cycle`) when toggling FFX-2 models live — fixed in `2ab6014db`**
   - **Finding:** Toggling FFX-2 models OFF/ON live with either the party picker open (`--picker-x2-toggle`) or battle swap-party open (`--battle-ux-x2-toggle`) did not leak inside `PartyPickerStage` (`kept 9->9`, `rts 39->39`) and kept poses moving with 0 exceptions, **but** leaked `+580 GOs/cycle` in `StateView3D` (`gos 3125->4901` in 3 picker cycles; `gos 2662->3812` in 2 battle cycles). `StateView3D.Rent` gated `TakeStaged` on `if (shown ...)`, so hidden/reserve actors (`shown == false`, i.e. battle reserve members and field actors behind the Triangle menu) never reused `_actorPool`, re-running full glTFast instantiation on every toggle while leaving prior copies parked in `_actorPool` (cap 16).
   - **Fix (`2ab6014db`, `lane(party-chooser-poses): reuse actor pool for hidden and reserve swaps`):** Extracted `StateView3D.TakeFromLists` so hidden/reserve actors still never steal reveal spares before reveal (`_revealLevel != MapLevel`) and never touch `_ready`, but reuse already-pooled instances from `_actorPool` once the room has revealed (`_revealLevel == MapLevel`). Added live `--picker-x2-toggle` and `--battle-ux-x2-toggle` self-tests; both now pass with **0 GO growth and 0 RT growth** (`gos 3125->3125`, `rts 39->39` in picker; `gos 2368->2368`, `rts 42->42` in battle).
   - **TDD test:** `ReserveIdleTests.HiddenReserveActorReusesActorPoolAfterRevealWithoutStealingReady` + both live toggle tests failed before (`+1,776` / `+1,150` GOs) and passed after (`0` / `0`).

5. **16:9 visual regression: Tidus shifted `+257 px` onto Wakka's card — fixed in `0b220ca78`**
   - **Finding:** Inspecting the lane's 16:9 shots (`shots/x2-16x9/01-hi-0-tidus-remastered.png`, `02-hi-1-wakka-remastered.png`, `04-hi-3-kimahri-remastered.png`) revealed that B382's hard 48° inward yaw cap left Tidus's sword protruding strongly left at 16:9 (`pMin = -1.41`, `ov = 0.62`), causing `PlaceOverflowQuad` to shift Tidus `+257 px` right directly onto Wakka's plinth (`cardWidth = 250 px`). Whenever another member was highlighted, Tidus disappeared completely behind Wakka leaving empty air above his plinth.
   - **Fix (`0b220ca78`, `lane(party-chooser-poses): relax Tidus yaw cap when narrow aspect overflows`):** Made `PickerFraming.MaxInwardYawFor("c001") = 48°` a soft cap that holds whenever overflow stays within `0.70 * maxShift` (keeping Tidus openly camera-facing on ultrawide 21:9, stopping at 54°/50° focused with feet on his own plinth), and relaxes inward up to `HardMaxInwardYaw = 72°` (68° focused) only when a narrower aspect (16:9) would otherwise push him off his own plinth onto Wakka. Verified visually at 16:9, 21:9, 4:3, and UI scale 1.5/2.0: Tidus now stands squarely above his own plinth at every aspect and remains clearly visible when Wakka or any other member is highlighted.
   - **TDD test:** `PartyPickerTests.TidusLeftEdgeStaysOnPlinthAt16By9WithoutShiftingOntoWakka` (failed before: `Tidus shifted +222 px (cardWidth=250 px) onto Wakka's plinth`; passed after).

## Audit notes

- **Draw order (`PickerEnsembleLayer` & `PickerDrawOrder`):** Verified `.picker-models-layer` sits inside `picker-panel` directly before `picker-cards` with `PickingMode.Ignore` and `Overflow.Visible`, so card click/hover hit areas and plinth layering are unchanged. `PickerEnsembleLayer.Sync` tracks each card's `Model.worldBound` (capturing CSS `translate` and `scale` transitions) and `Root.resolvedStyle.opacity`, and `Generate` maps each quad via `ChangeCoordinatesTo` with straight-alpha vertex tint matching `PartyPickerComposite.shader`. `MemberStrip` keeps `delegatedToLayer: false` and works cleanly on Status/Overdrive pages. Verified highlighted card wins for keys, pad, and mouse hover (with `hoverOverCursor` tie-break).
- **Class census:** Verified via codebase grep that only `PartyPickerStage` (chooser + `MemberStrip`) and `StateView3D` (active + battle swap-party reserve portraits) pose 3D party member models; `FormationView`, `AeonsPage`/`EnemyModelPreview`, `SpoilsModelStage`, and `LoadingView` do not.
- **Cost comparison (`0b220ca78`, `devsave=109`):**
  - `x-boss` (`1920x1080` headless Radeon 8060S, has `FFX2_Data.vbf`):
    - **FFX-2 OFF:** Shut `picker 0.0001 / 0.0015 ms`, `gc 252 B/frame (picker-own 0.0)`; Triangle `picker 0.0169 / 0.0572 ms`, `gc 264 B/frame (picker-own 0.0)`; Open `picker mean 0.9321 p95 1.1659 p99 1.3383 ms`, `main-work 11.54 / 14.61 ms`, `render 3.93 / 4.60 ms`, `gpu 3.31 / 4.25 ms`, `gc 287 B/frame (picker-own 0.0 B/frame)`.
    - **FFX-2 ON (`x2_c001`, `x2_c026`):** Shut `picker 0.0001 / 0.0014 ms`, `gc 253 B/frame (picker-own 0.0)`; Triangle `picker 0.0236 / 0.0680 ms`, `gc 269 B/frame (picker-own 0.0)`; Open `picker mean 1.5991 p95 2.1711 p99 2.4275 ms`, `main-work 13.54 / 16.41 ms`, `render 4.48 / 5.34 ms`, `gpu 2.47 / 2.97 ms`, `gc 296 B/frame (picker-own 0.0 B/frame)`.
    - The ~0.4–0.65 ms main-thread delta with FFX-2 ON is managed FK retargeting + 10 draped cloth/hair chains for Yuna/Rikku while the full-screen menu is open; shut cost stays `0.0001 ms` and picker-own GC is `0.0 B/frame` in both modes.
  - `x-left` (`--exclusive`, `1861x1024` windowed Radeon RADV; FFX-only as `FFX2_Data.vbf` is not present on `x-left`):
    - `GPU during the run: others 0.6% on average, 1.2% at most (18:22:29 gnome-shell:1.2), over 22 samples; GPU busy 44% on average; shader clock 800-1875 MHz, memory clock 100-875 MHz; box CPU busy 20% on average, 35% at most`
    - Open: `picker mean 0.9308 p95 1.0088 p99 1.1953 ms`, `main-work 13.76 / 15.50 ms`, `render 6.46 / 7.34 ms`, `gpu 6.43 / 6.50 ms`, `gc 296 B/frame (picker-own 0.0 B/frame)` (down from pre-fix `807 B/frame`, `picker-own 512.0 B/frame`).

## Checks (`0b220ca78`)

- **`tools/unity.sh check`:** `FFXU compile ok (dotnet: 15 projects, 38s)` (0 errors).
- **`tools/unity.sh test EditMode "PartyPicker|Formation|Portrait|ModelDetail|MenuModels|AnimClip|Reserve|Retarget"`:**
  `total="215" passed="212" failed="0" inconclusive="0" skipped="3"` (`6.96 s`).
- **`python3 -I tools/check-privacy.py`:** `privacy: clean`.
- **Live toggle (picker open, `x-boss`, `devsave=109`):** `PASS (live X2 toggle verified while picker open (7 rows, zero leaks))` — `kept 9->9, live 9->9, rts 39->39, gos 3125->3125`; `log-scan: 0 exception/error line(s)`.
- **Live toggle (battle swap-party mid-battle, `x-boss`, `devsave=109 --battle=34,0,0 --party=00020301040506ff`):** `PASS` across warm-off/on + 2 full OFF/ON cycles — all 4 reserve idles (`c002 0x1047`, `c005 0x1011`, `c006 0x1003`, `c007 0x1000`) moved after every toggle, `rts 42->42, gos 2368->2368`; `log-scan: 0 exception/error line(s)`.
- **Exact sweep (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/party-chooser-poses-review tools/xleft.sh --host x-left sweep 7 15 27`):**
  - `7: PASS, checkpoint matched=True, mean=9.263, 20.6 s`
  - `15: PASS, checkpoint matched=True, mean=6.897, 23.1 s`
  - `27: PASS, checkpoint matched=True, mean=6.681, 21.0 s`
  - `3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: 6.897 / 9.263 (0–255).`

## Pictures inspected directly

Inspected the lane's original shots (`shots/x2-16x9/`, `shots/x2-21x9/`, `shots/ffx-16x9/`, `shots/strip-x2/`, `shots/swap-x2/`) and our post-fix `0b220ca78` captures (`review-shots/`):
- **16:9 FFX-2 ON (`review-shots/16x9/`, Remastered & Classic):** Tidus (`01`, `09`) now stands squarely above his own plinth with his sword inside the left edge and draws cleanly in front of Wakka; when Wakka (`02`), Rikku (`03`, `11`), Yuna (`05`, `13`), or Auron (`07`) is highlighted, the active character draws cleanly in front of both neighbours and Tidus remains fully visible over his own plinth. Mouse hover on Wakka (`08`) with cursor on Tidus puts Wakka cleanly in front. FFX-2 Yuna (`x2_c001`) holds Nirvana cleanly in both hands in her FFX battle idle (`0x1047`); FFX-2 Rikku (`x2_c026`) plays her FFX battle idle (`0x1000`) wearing her FFX claw (`w062`) and targe (`w098`), with her long red-gold scarf draped straight down her front and the `+0.10` elevated camera pitch giving a modest, non-low-angle framing.
- **21:9 FFX-2 ON (`review-shots/21x9/`, Remastered & Classic):** Tidus (`01`, `09`) faces openly toward the lens (`50°` focused) with both feet cleanly anchored over his own plinth and draws in front of Wakka; Wakka (`02`), Rikku (`03`), and Yuna (`05`) highlight cleanly in front of neighbours.
- **4:3 (`review-shots/4x3/`) & UI scale 1.5 / 2.0 (`review-shots/scale15/`, `review-shots/scale20/`):** All 7 companions and plinths scale cleanly with `PickerEnsembleLayer`, no clipping or hit-area drift; `MemberStrip` (`4x3/03-status-strip-remastered-a.png`) shows Kimahri enlarged and FFX-2 Yuna/Rikku in FFX idles with weapons and zero `_modelsLayer` bleed.
- **Battle swap-party avatars (`review-shots/swap/part2-list-16x9-{remastered,classic}.png`):** Circular reserve avatars in both Remastered and Classic show FFX-2 Yuna holding Nirvana in `0x1047` and FFX-2 Rikku in `0x1000` with draped scarf, matching Wakka and Lulu.

## Follow-ups

- None blocking. Optional future polish: `x-left`'s shared game folder lacks `FFX2_Data.vbf` (only `x-boss` has it), so any future `x-left --exclusive` FFX-2 GPU benchmark would need `FFX2_Data.vbf` staged there.
