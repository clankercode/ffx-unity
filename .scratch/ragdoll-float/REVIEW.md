land with follow-ups
reviewed head 7d955cd03

# Independent Review: B345 ragdoll-float

## Findings

### 1. Causes, model kinds, and FXBV water bit
- **Curl cause verified.** `git show 58c5f4108` confirms that commit switched `ConfigurableJoint` construction from the bind pose to the live fall pose, making any curled pose each joint's zero-rotation rest. Building joints about `BoneDriver`'s rest pose with anchors from the fall pose fixes the root cause.
- **Model kinds verified, one scale bug found and fixed (`bf245b4bc`).**
  - `BoneDriver` captures local rest matrices once on fresh `Attach()` before game poses are applied across FFX party (`c001`–`c007`), FFX-2 replacements (`AttachX2Canonical`), HD party models (`c101`–`c107`, including `RestRotationOverrides`), and `StandInHumanoid`; pooled actors keep their original `BoneDriver`.
  - Only party members (`Kind == 0`, `b.Index < 20`) build ragdolls; monsters and aeons only spawn kinematic pushers (`Pusher = true`, no joints). Classic look disables ragdolls (`!Looks.LiveLook.Classic`), confirmed live in both underwater and land battles.
  - **Bug:** `RagdollRig.RestPlaces` saved/restored `localPosition` and `localRotation`, but never `localScale`. Any scaled bone in the fall pose or any mirrored rest matrix (decomposed by `StateView3D.Pose` into paired `Rotation` + negative `Scale`) skewed `RestPlaces` when building joints. Fixed in `bf245b4bc`.
- **Water bit verified.** `native/ffx-unity-core/src/battle.rs` reads `BTL_UNDERWATER` (`0x0112_c9ce`, matching `MsBattleWater` / formation byte 3 in `upstream/ffx-rust/crates/ffx-battle/src/read.rs:454`), gated on `in_battle`, and packs it into FXBV header byte 50 bit 0 (`BattleView.WaterBattle = 1`). This comes from the game's own battle formation flag and covers every underwater battle, not only `mtgz07_a`.

### 2. Census metric, Rikku's 8.5° reading, and `rikku-sheet.png`
- **8.5° was a real fragile near-fail, partially caused by unsplit `Widen()` (fixed in `21849da66`).**
  - Commit `9d395a1c5` split `Over()` into `SwingTwist`, but left `Widen()` widening both swing and `TwistFrom` by the single total angle `Quaternion.Angle(rest, fall)`. A ~90° knee or hip swing bend widened a 10°–12° twist limit to ~90° during the 1.2 s ease window, letting joints accumulate twist under impact before limits closed.
  - After splitting `Widen()` into swing + twist (`21849da66`), Rikku's worst joint (`SkeletonNode_11`) on the same `--devsave=58 --battle=8,0,0 --ragdoll-census=low` run dropped from **8.5° to 6.6°** (Yuna 2.0°, Lulu 0.6°, Tidus 0.5°, Wakka 2.3°). The remaining 6.6° is fair PhysX PGS solver compliance (`projectionAngle = 25°`, `solverIterations = 12`) while her torso rests propped on her left arm/knees after Water Flan's `Water` hit (`speed 13`), leaving ~3.4° headroom under the 10° ceiling.
- **`REPORT.md` inverted `rikku-sheet.png`, and devsave 58 Rikku fell from Sleep rather than her low-HP kneel.**
  - Inspecting `.scratch/ragdoll-float/pictures/rikku-sheet.png`: Row 0 (`rikku-lowhp-before-ffx`, legacy `--ragdoll-rest=fall`) actually lies flat with **straight legs** (`lying 0.95`, upper-body joint `SkeletonNode_42` locked at 104.5° past limits / trunk bend 113.7°), while Row 1 (`rikku-lowhp-after-ffx`, fixed) shows her propped on her left arm with **slightly bent knees** (`lying 0.89`, trunk bend 20.9°); Row 2 (`after-x2`) lies flat on her back. `REPORT.md` had Row 0 and Row 1 backwards ("legacy has her legs folded under her; fixed, they are straight").
  - In `01-census-b6-low-hp.png` and our rerun, Rikku carries **Sleep (`ZZz`)** from a party member's Sleepstrike weapon in devsave 58, so she fell from the hunched standing Sleep idle rather than her true crouched low-HP kneel (owner bug 1213 `dome00_a`). The joint-rest fix is general and already verified against severe curl in unit tests (`99.4°` -> `1.0°`) and across the rest of the party, but a live low-HP Rikku shot without Sleep is logged as a follow-up.

### 3. Cost (`--exclusive` on x-left, 1920×1080 fullscreen Vulkan, `mtgz07_a`, `--devsave=7 --battle=67,0,0`)
- The implementer's `REPORT.md` cited pre-`9d395a1c5` cost logs (recorded *before* `Settled()` sleep existed) and compared `mainWork on` across runs whose baseline `mainWork off` drifted (`2.789 -> 3.206 ms`) from host CPU load.
- Independent `--exclusive` measurements at `7d955cd03`:

| Run | 60 fps falling | 60 fps lying | Uncapped `mainWork` ON / OFF (ON−OFF) | Uncapped render ON / OFF | Uncapped GPU ON / OFF | Alloc |
|---|---:|---:|---:|---:|---:|---:|
| Legacy air (`--ragdoll-cost=10 --ragdoll-rest=fall --ragdoll-medium=air`) | 0.444 ms (Sim 0.309) | 0.323 ms (Sim 0.195) | 3.053 (p95 4.804) / 2.964 (p95 4.476) (**+0.089 ms**) | 1.519 / 1.527 | 3.457 / 3.457 | 0 B |
| Fixed water (`--ragdoll-cost=10`, lying overlaps `Settle=9 s`) | 0.513 ms (Sim 0.353) | 0.424 ms (Sim 0.283) | 3.618 (p95 5.452) / 3.375 (p95 4.904) (**+0.243 ms**) | 1.475 / 1.495 | 3.607 / 3.522 | 0 B |
| Fixed water settled (`--ragdoll-cost=18`, lying at t=10..19 s > `Settle=9 s`) | 0.466 ms (Sim 0.322) | 0.351 ms (Sim 0.228) | 4.067 (p95 6.177) / 3.997 (p95 5.958) (**+0.070 ms**) | 1.567 / 1.610 | 3.930 / 3.895 | 0 B |

- Exact `GPU during the run:` lines for the three runs above:
  - Legacy air (`20261215-015144-4171615.log`): `GPU during the run: others 0.0% on average, 0.6% at most (01:52:58 gnome-shell:0.6), over 21 samples; GPU busy 40% on average; shader clock 800-1960 MHz, memory clock 100-875 MHz; box CPU busy 23% on average, 34% at most`
  - Fixed water 10 s (`20261215-015424-48587.log`): `GPU during the run: others 0.0% on average, 0.7% at most (01:55:10 gnome-shell:0.7), over 20 samples; GPU busy 42% on average; shader clock 800-1980 MHz, memory clock 100-875 MHz; box CPU busy 32% on average, 52% at most`
  - Fixed water 18 s (`20261215-015704-118656.log`): `GPU during the run: others 0.0% on average, 0.5% at most (01:57:21 gnome-shell:0.5), over 31 samples; GPU busy 43% on average; shader clock 800-1440 MHz, memory clock 100-875 MHz; box CPU busy 57% on average, 75% at most`
- **Verdict on cost:**
  - The 0.4 ms falling check failing in `mtgz07_a` is **not** "box noise": even legacy air measures `0.444 ms` falling there because `mtgz07_a` has two large swimming Maelspikes (`m054`, size 45.7) plus Splasher (`m073`) continuously moving as kinematic pushers (the 0.4 ms bar was calibrated on Besaid `34,0,0`).
  - Water's awake drifting bodies **are** the extra cost during the first 9 s: **+0.069 ms** falling (`0.444 -> 0.513 ms`) and **+0.101 ms** lying (`0.323 -> 0.424 ms`) in `--ragdoll-cost=10` because Phase 1 (`t=6..11 s`) runs while bodies are still drifting under `Settle = 9 s`.
  - Once settled (`--ragdoll-cost=18`, Phase 1 strictly after `Settle = 9 s`), water lying drops to **0.351 ms** (`+0.028 ms` vs air even at higher box CPU load) and uncapped `mainWork` ON−OFF drops to **+0.070 ms** (vs air's `+0.089 ms`), with **0 B/frame** and **0 ms GPU delta**. Steady-state cost is within budget; the active underwater drift adds ~0.07–0.10 ms transiently for 9 s.

### 4. KO hand-back, revive, concurrent deaths, and teardown
- **KO hand-back and revive:** Clean in both media. Live underwater census handed back every body within 0.01–0.13 u (weapons 0.00–0.06 u); live land census within 0.02–0.62 u. `RagdollReturn.ShortestRun = 0.3f > 0.25f` ensures `RagdollRig.Ground()`'s vertical blend reaches 0 before hand-back completes, and `Body.Ease()` now wakes sleeping limbs while limits are still narrowing (`21849da66`).
- **Second body dying while a first settles + teardown while awake:** Audited and hardened in `7d955cd03`:
  - `RagdollDirector.LowerFloor()` previously left already-`Settled` underwater bodies asleep at the old floor height when a new body lowered `_baseFloorY`; it now clears `b.Settled = false` and wakes them so they re-settle smoothly at the updated floor.
  - `RagdollMedium.RestHeight(size)` had no `Spring > 0` guard or `>= 0` clamp (a small/zero spring or large weight could yield a negative rest height or `NaN`); now returns `0f` when `Spring <= 0f` and clamps `>= 0f`.
  - `RagdollDirector.Clear()` now resets `_justFell` and `_pushersAwake` cleanly when a room/battle ends while bodies are awake; verified zero leaked bodies/colliders in PhysX and zero NaNs.
  - `RagdollSelfTest.Census()` previously gated settle on `Time.unscaledTime` wall-clock instead of game-time `body.Age`, which could mis-time slow/paused runs; now waits on `body.Age`.

## Fixes (each with a failing-first test)

1. `85bcfa519` — `Merge branch 'ffxu-dev' into lane/ragdoll-float`
   - Brought lane up to `ffxu-dev` (B348–B350 + native changes) and rebuilt/installed `libffx_unity_core.so`.
2. `bf245b4bc` — `lane(ragdoll-float): apply and restore bone localScale in RestPlaces`
   - `RagdollRig.cs`: save/apply/restore `localScale` alongside position/rotation in `RestPlaces`.
   - Test (`RagdollTests.cs`): `RestPoseAppliesAndRestoresBoneScaleForScaledAndMirroredBones` (failed before fix: `RestSpread` 12.647 vs expected 13.856; passed after).
3. `21849da66` — `lane(ragdoll-float): split swing/twist in Widen and wake bodies in Ease`
   - `RagdollRig.cs`: split `Widen()` via `SwingTwist` so pure swing bends do not blow out twist limits; wake bodies in `Ease()` while narrowing.
   - Test (`RagdollTests.cs`): `WideningSplitsSwingAndTwistAndEasingWakesSleepingBodies` (failed before fix: `highAngularXLimit` widened to `81.0°` instead of `<= 22.0°` on pure swing; passed after; `FloatingAndEasingAllocateNothing` remains 0 B).
4. `7d955cd03` — `lane(ragdoll-float): clamp RestHeight, unsettle on floor drop, game-time census`
   - `RagdollMedium.cs`, `RagdollDirector.cs`, `RagdollSelfTest.cs`: guard/clamp `RestHeight >= 0`, unsettle & wake underwater bodies on `LowerFloor`, reset `_justFell`/`_pushersAwake` in `Clear()`, use `body.Age` in `Census()`.
   - Test (`RagdollTests.cs`): `RestHeightStaysNonNegativeAndTwoUnderwaterBodiesSettleAndTearDownCleanly` (failed before fix: `RestHeight(2f)` was `-0.482f < 0`; passed after, also covering concurrent 2nd death mid-settle and awake teardown leaving 0 PhysX colliders).

## Checks (at HEAD `7d955cd03`)

- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "Ragdoll|Battle"`: **334/334 PASS**, 0 failed, 0 skipped.
- `tools/unity.sh build linux64`: `FFXU build linux64: Succeeded (0 errors)` (with rebuilt native `.so`).
- Live runs (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ragdoll-float-review`, dev saves only, hidden runs on `x-boss`):
  - Underwater Remastered (`--devsave=7 --battle=67,0,0 --ragdoll-census`): **PASS 10/10** (water bit `1`; `c001` 0.0° over, hips 14.8, lowest 4.8, hand-back 0.13 u; `c002` 0.0° over, hips 13.6, lowest 8.9, hand-back 0.01 u; `c005` low HP 0.0° over, hips 18.3, lowest 7.7, hand-back 0.10 u).
  - Low-HP Remastered Rikku/Yuna/Lulu (`--devsave=58 --battle=8,0,0 --party=06010500020304ff --ragdoll-census=low`): **PASS 10/10** (`c007` Rikku **6.6°** at `SkeletonNode_11`, hand-back 0.21 u; `c002` Yuna 2.0°, hand-back 0.02 u; `c006` Lulu 0.6°, hand-back 0.03 u; also exercised a real mid-census KO on Rikku while Yuna/Lulu ran).
  - Low-HP Remastered Rikku/Tidus/Wakka (`--devsave=58 --battle=8,0,0 --party=06000401020305ff --ragdoll-census=low`): **PASS 7/7** (Tidus 0.5°, Wakka 2.3°; Rikku fell as real KO concurrently).
  - Classic underwater (`--devsave=7 --battle=67,0,0 --look=classic --selftest-pose`): exit 0, 0 errors, `ffxu look: Classic`, 0 ragdolls.
  - Classic battle (`--devsave=58 --battle=8,0,0 --party=06010500020304ff --look=classic --selftest-pose`): exit 0, 0 errors, `ffxu look: Classic`, 0 ragdolls.
- Sweep (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ragdoll-float-review tools/xleft.sh --host x-left sweep 7 15 27`): **3/3 PASS, 3 exact map/update matches, 3/3 within 12/255** (7: mean 9.257, 15: 6.893, 27: 6.681).
- Boxes cleaned: `tools/xleft.sh --host x-left clean --all` and `tools/xleft.sh --host x-boss clean --all`.

## Follow-ups

1. **Rikku low-HP census without Sleep:** Re-capture a live low-HP Rikku KO in a battle/party without Sleepstrike (so she falls from her crouched low-HP kneel, matching owner bug 1213 `dome00_a`), and optionally log worst swing vs twist separately in `RagdollSelfTest.Census`.
2. **`--ragdoll-cost` lying phase underwater:** Have the lying phase wait for `Medium.Settle` (9 s) in water battles instead of a fixed 6 s, so `lying` measures settled steady-state rather than mid-drift, and document/adjust the 0.4 ms bar for pusher-heavy battles like `mtgz07_a` vs Besaid `34,0,0`.
3. **Update `REPORT.md` `rikku-sheet.png` caption** if kept for release notes (Row 0 is legacy with straight legs / locked upper body; Row 1 is fixed propped on her arm).

## Try in build NNN
- `mtgz07_a` (or any underwater battle): KO two party members a few seconds apart and revive one — both should float up ~1 body height, drift/tumble gently, settle, and hand back smoothly on Phoenix Down without popping.
- `dome00_a` (or any land battle): KO Rikku while she is crouching at low HP (without Sleep) — she should relax onto the floor instead of staying locked in her kneel.
