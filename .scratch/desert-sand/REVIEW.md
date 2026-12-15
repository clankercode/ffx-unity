land
reviewed head bacc0e115

# Independent review of B393 `desert-sand`

Merged `ffxu-dev` (`f22e21adb`, including B383 `summon-fx`) into `lane/desert-sand` (`2a4382c6c`), audited the native `vfx_cull` hooks and ABI against `upstream/ffx-rust` (read-only), verified B383 `EffectBlend` / `AtOne` coexistence with `GrowthHold`, stress-tested `GrowthHold.CarriedQuads` (gradient alpha, identical particles, non-quad/line draws, ×2/×4 update spans, B248 rooms `kami00`/`kami03`, and Sin's `sins02` clouds for B405), fixed four defects in separate commits with fail-first tests, inspected the implementer's captures and took independent `bika03` (default, `--no-own-vfx-camera` A/B, `--speed=4`) and `kami00` captures, and ran all required native, Unity, and `x-left` sweep checks.

## Audit Findings

1. **Native hook safety & ABI (`vfx_cull.rs`, `abi/fx.rs`, `ffx_unity_fx.h`, `smoke.c`, `FfxGame.Fx.cs`, `CameraMath.cs`, `CameraModes.cs`):**
   - Verified against `upstream/ffx-rust` (`m5main_loop.rs`, `fp.rs`, `render_data.rs`, `view.rs`, `camera.rs`, `part.rs`, `ppp.rs`, `draw.rs`, `mdl_cam.rs`, `foot3d.rs`):
     - `Sg_MainLoop::draw_screen` writes `g_pppCameraMatrix` (`0x0230ff60`) via `pppSetPartMatrix` and `g_pppFillMatrix` (`0x0230fca0`) via `sceVu0InversMatrix4x4` right before `yiCallFieldParticle` → `pppFpLoop` (`0x00729ab0`).
     - `ppp_fp_loop` uses an `InFpLoopGuard` RAII flag (preventing re-entry double-swap) and two `RestoreBytes64` RAII guards restoring `g_pppCameraMatrix` and `g_pppFillMatrix` on every exit path (normal return, early return when `FP_DISP == 0`, re-entry, or unwind).
     - `MsCopyCameraMatrix` (`0x007c0070`) only substitutes the own-camera matrix when `should_override_camera_copy(in_fp_loop, has_own_camera, out)` holds (`out == g_pppCameraMatrix` strictly inside `pppFpLoop`), returning `Ret::eax(out)` (`FFXVu0CopyMatrix` returns `this`). `UpdatePhyreViewProjectionMatrix` copies into a stack local, so it passes through untouched.
     - `updateVFXRenderData` and `updateVFXRenderDataShp` copy `g_pppFillMatrix` synchronously into each fill request on the main thread inside `pppFpLoop` before worker threads execute. `g_pppFillMatrix2/3` are only used by `ZCLIP`, already bypassed when `BYPASS == true`. `g_pppFpWoodMatrix` (`0x0230fea0`) is only read inside `pppFpLoop`; `pppFpPointLight` reads `g_pppWorldMatrix`; sound panning (`foot3d.rs`) reads `0x013282c8`; gameplay/collision never read `g_pppCameraMatrix`.
     - `CameraMath.BuildFieldViewMatrix` matches `MsCameraMatrix` (`view.rs`) and `GameStateView.FieldPoint` `(x, -y, z)` sign-for-sign.
     - `CameraModes.cs` clears `OWN_CAMERA` and `BYPASS` whenever Game camera is drawn (Game mode, battle, unlocked cutscene, menu, movie, 2D room, room change, `CloseUp != null`, and `OnDestroy`).
     - ABI parity verified across `ffx_unity_fx.h`, `abi/fx.rs`, `smoke.c`, `FfxGame.Fx.cs`, `NativeExportsTests.cs`, and `nm -D` on the built `libffx_unity_core.so`.
   - Live Game-camera A/B (`bika03-final` vs `bika03-no-own` with `--no-own-vfx-camera`): `draws-game.txt` is identical (`camPos=(-269.8,40.5,-213.6)`, `bika03-fp14 ctr=(-269.8,36.4,-202.3)`, `held>0 = 4`, `fp15 verts = [4, 28, 32, 36, 40, 44]`). In Third-person (`camPos=(-364.2,62.9,-4.8)`), default centers `bika03-fp14` at `(-364.2,58.8,6.5)` around the drawn camera whereas `--no-own-vfx-camera` leaves it floating at `(-269.8,36.4,-202.3)`.

2. **B383 (`EffectBlend` / `EffectDrawView.AtOne.cs`) + B393 (`GrowthHold`) interaction:**
   - `ApplyGrowthHold()` stamps `HeldVertices` once per decoded capture ahead of `FlickerObserve`, `AtOneTake`, and `_blend.Begin`.
   - On a `CarriedQuads` release (`56 → 60` verts), `EffectBlend.Match` sees `56 != 60` (`match[i] = -1`), so it never cross-slot smears; blending resumes on the next steady `60 → 60` update.
   - On a held growth (`HeldVertices > 0`), `GrowthHold.WithholdHeld` marks held tail slots unblendable (`_keptFlags = 0`, `_keptPositions = NeverBlend`) and B383's `EffectBlend.TrianglesScrambled` only inspects `ia/ib/ic < d.VisibleVertices` with `BlendableFlags`. Covered by new zero-allocation test `CarriedQuadsAndEffectBlendCoexistWithZeroAllocations` (`Allocations.LeastBytes == 0 B`).

3. **`GrowthHold.CarriedQuads` stress-test & B248 / `sins02` (B405) check:**
   - Found and fixed four edge cases in `GrowthHold.cs` (see Fixes below).
   - **B248 rooms (`kami00`, `kami03`)**: In the census (`census-135/2/carried.tsv`), `kami00` (map 140) had `20` held growths / `0` carried releases and `kami03` (map 162) had `30` held growths / `0` carried releases. Independent live `kami00` stills (`--devsave=51`, `--hold-shot --hold-update=120`) in both Remastered and Classic show clean Thunder Plains mist, rain, and Save Sphere with zero colour bars. (`azit03` map 280 timed out in the warp census; stale-colour and non-quad rejection are covered by EditMode tests.)
   - **Sin's `sins02` clouds (B405) — NOT the `CarriedQuads` class**:
     - Captured 120 updates in `sins02` (map 203, `--devsave=82`) both default (`draws-game.txt`, `draws-third.txt`, `draws-valley.txt`) and `--fx-hold-last-only`.
     - Cloud emitters (`sins02-fp34..fp43`, `13824_19_0_0_128_128.dds.phyre`, 8-quad/32-vert puffs): **0 `CarriedQuads` releases** across all 33 growths in the default run (`12 + 9 + 12`, all 33 held) and all 23 growths with `--fx-hold-last-only` (`12 + 3 + 8`, all 23 held). Those growths genuinely contained stale/unwritten B248 slots (e.g., `upd=188 sins02-fp35 64→128: vc=108/128, vu=124/128, deg=32, a=(0.0..1.0)`), so keeping them held is right.
     - Instead, unheld (`held=0`) flashes occur at **constant vertex counts** (`192→192`, `256→256`, `128→128` — not growths): 7 constant-size events in default `draws-valley.txt` and 11 in `--fx-hold-last-only` (e.g., `upd=297..298 sins02-fp42 192→192`, `upd=306..308 sins02-fp37 192→192`, `upd=307 sins02-fp35 256→256`, `upd=307 sins02-fp36 128→128`) where 16–32 triangles collapse (`deg=16/32`), `vc`/`vu` drop (`vc=186/192, vu=180/192`), and alpha spikes to `a=1.000` (vs normal cloud max `0.28..0.48`) right before shrinking. That belongs in B405, not B393.
   - **×4 live check (`bika03-x4`, `--speed=4`)**: `draws-game.txt` (45 updates, `held>0 = 0`) and `draws-valley.txt` (45 updates, `held>0 = 0`, `fp15 verts = [4, 56, 60]`) ran flash-free; the single `held=4` event in `draws-third.txt` was a genuine `vc=59/60, deg=4` invalid tail quad rightly kept held.
   - **Cost & allocations**: Zero managed allocations per tick (`CarriedQuadsAndEffectBlendCoexistWithZeroAllocations`: `0 B` via `Allocations.LeastBytes`; stack-allocated `Span<ulong>` bitset; `LineList` rain draws like `kami00-fp20` 2000 verts now skipped in `RecordQuads`).

## Fixes (each in its own commit with a fail-first test)

1. **`895251ee2` — `lane(desert-sand): allow gradient-alpha corners in CarriedQuads`**
   - **Bug**: `TrySummarizeQuad` accepted gradient-alpha quads where at least one corner has `a > 0`, but `SameCarriedColour` rejected any corner with `a <= 0`, needlessly holding soft-edged/gradient carried tail quads.
   - **Fix**: Relaxed `SameCarriedColour` to `prev.a >= 0f && cur.a >= 0f` (all-zero-alpha quads remain rejected by `TrySummarizeQuad`).
   - **Test**: `DesertSandTests.CarriedQuadsReleasesGradientAlphaQuadShiftedIntoTail` (failed before fix, passed after).

2. **`f11c5ee79` — `lane(desert-sand): require 1-to-1 matching in CarriedQuads`**
   - **Bug**: `CarriedQuads` matched each tail quad independently without claiming prior quads, allowing a single prior quad to justify arbitrarily many identical-looking tail quads (many-to-one).
   - **Fix**: Reject `addedQuads > prevLen` and track claimed prior quads with a zero-allocation `Span<ulong>` stack bitset (`MaxCarriedPrevQuads = 16384`), greedily picking the closest unclaimed match.
   - **Test**: `DesertSandTests.CarriedQuadsRejectsManyToOneMatchForIdenticalParticles` (failed before fix, passed after).

3. **`798d90906` — `lane(desert-sand): skip GrowthHold quad rules for lines and meshes`**
   - **Bug**: `GrowthHold.Apply` ran `RecordQuads`, `PairedQuads`, and `CarriedQuads` on `LineList` draws (e.g., 1000–2000 vert Thunder Plains rain) and non-quad triangle meshes whenever `Vertices % 4 == 0`.
   - **Fix**: Added `bool isQuads = true` to `GrowthHold.Visible` and passed `isQuads = !d.LineList && (d.IndexCount == 0 || whole * 3 == d.IndexCount * 2)` from `GrowthHold.Apply` (matching `EffectBlend.Group`).
   - **Test**: `DesertSandTests.GrowthHoldSkipsQuadExceptionsForNonQuadMeshesAndLines` (failed before fix, passed after).

4. **`bacc0e115` — `lane(desert-sand): scale CarriedQuads span for high speed`**
   - **Bug**: `GrowthHold` compares captures up to `MostApart = 4` updates apart (common at ×2/×4 when `UpdateCursor` skips updates), but `CarriedQuads` used fixed 1-update size/move/alpha tolerances, risking false holds across multi-update steps.
   - **Fix**: Scale size (±8%/upd, cap 25%), move (max 12% or 1.5 u/upd, cap 36%), and alpha (±0.12/upd, cap 0.35) tolerances by `span = clamp(_update - _olderUpdate, 1, MostApart)` while keeping `CarriedRgbDelta = 0.025` tight (`span == 1` is unchanged). Updated `Runtime/Effects/README.md`.
   - **Tests**: `DesertSandTests.CarriedQuadsScalesTolerancesAcrossMultiUpdateStepsAtHighSpeed` (failed before fix, passed after) and `DesertSandTests.CarriedQuadsAndEffectBlendCoexistWithZeroAllocations` (0 B via `Allocations.LeastBytes`).

## Pictures Inspected

- **Implementer's captures (`.scratch/desert-sand/`)**:
  - `before-bika03/third-{remastered,classic}.png` vs `after-bika03/third-{remastered,classic}.png` & `after-bika03-21x9/third-remastered.png`: Before clearly shows the floating faceted `bika03-fp14` sand shell suspended mid-air above the dunes; After removes the floating shell completely in both looks and at 21:9, leaving clean ambient sand around the drawn camera.
  - `before-diff-clip-valley-{remastered,classic}.png` vs `after-diff-clip-valley-{remastered,classic}.png`: Before shows a large solid bright-yellow/green whole-cloud pop in the frame-to-frame diff across Cactuar Valley; After shows only faint smooth edge drift.
  - `after-frame-clip-third-remastered.png` & `after-diff-clip-third-remastered.png`: Clean continuous sand drift with zero floating sphere.
- **Independent review captures (`.scratch/desert-sand/review/` on final `bacc0e115`)**:
  - `bika03-third-{remastered,classic}.png` vs `bika03-third-no-own-remastered.png`: Default (`bacc0e115`) has zero floating sand shell over Tidus in both looks; `--no-own-vfx-camera` reproduces the ghostly faceted sand sphere hanging over Tidus in mid-air.
  - `bika03-valley-{remastered,classic}.png`: Dense, smooth golden sand mist across Cactuar Valley around the Cactuar stone and cacti in both Remastered and Classic, with `0/45` updates held (`draws-valley.txt`).
  - `kami00-{remastered,classic}.png`: Clean Thunder Plains ground, drifting mist, rain streaks, and Save Sphere in both looks with zero B248 green/purple colour bars.

## Checks (on final head `bacc0e115`)

- `tools/native.sh clippy`: **PASS** (0 warnings).
- `tools/native.sh test linux`: **PASS** (all workspace + `smoke.c` + live-game tests passed, 0 game-gated skipped).
- `tools/unity.sh check`: **PASS** (`FFXU compile ok`).
- `tools/unity.sh test EditMode "DesertSand|GrowthHold|Effect|Fx|GameFrames|Camera|NativeExports|AtOne|Flicker|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`: **PASS** (`370/370` passed, `0` failed, `0` inconclusive, `4` skipped `EffectsWireTests.ScreenOverlayBlendsInGamma` headless; `.scratch/unity-EditMode.XDKx6dtT.xml`).
- `tools/unity.sh build linux64`: **PASS** (`FFXU build linux64: Succeeded (0 errors)`).
- Live `x-boss` headless runs (`bacc0e115`, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/desert-sand-review`):
  - `bika03-final` (`--devsave=64 --selftest-desert-sand=bika03-final --desert-no-clips`): **PASS**, `log-scan: ok` (0 errors).
  - `bika03-no-own` (`--no-own-vfx-camera` A/B): **PASS**, `log-scan: ok` (0 errors); Game-camera draws bit-identical.
  - `bika03-x4` (`--speed=4`): **PASS**, `log-scan: ok` (0 errors); `0/45` valley updates held.
  - `kami00` (`--devsave=51 --hold-shot --hold-update=120`, both looks) and `sins02` (`--devsave=82`, default vs `--fx-hold-last-only`): **PASS**.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/desert-sand-review tools/xleft.sh --host x-left sweep 7 15 27`: **PASS** (`3/3` PASS, `3/3` exact map/update matches, `3/3` within `12/255`; save 7 `mean=9.184`, save 15 `mean=6.893`, save 27 `mean=6.681`; median `6.893` / worst `9.184`).
- Cleaned remote run folders on both `x-left` (`296M`) and `x-boss` (`700M`).

## Follow-ups

- **B405 (`sins02` flashing clouds)** is confirmed to be a separate class (constant-vertex-count `192→192`/`256→256`/`128→128` retiring-slot `a=1.000` / `deg=16..32` spikes on `sins02-fp35/36/37/42`, with `0` `CarriedQuads` releases) and remains tracked under `docs/lanes/briefs/B405-sin-clouds-flash.md`.
