land
reviewed head d938ba6e4

# Review of B326 `zombie-pulse` (actor shade-colour pulses & `Ch_SetShadeCol`)

Merged `ffxu-dev` (`83425df3e`, cleanly keeping B316/B321/B327/B329), audited against `upstream/ffx-rust`, fixed every defect found, and re-verified native, EditMode, live GPU/spell/status checks, exclusive A/B cost, and sweep 7/15/27.

---

## 1. Findings & Fixes

1. **Native ring depth too small for ×8/×16 speed (`898df0c27`)**
   - `native/ffx-unity-core/src/actor_hsv.rs` kept `KEPT = 8` updates. At ×8 speed (240 updates/s) a 60 Hz frame spans 4 updates and a minor hitch evicts `view.Previous.Update`.
   - **Fix:** Bumped `KEPT` from `8` to `32` (matching `cheats.rs`/`fxevents.rs`/`media.rs`), updated `native/include/ffx_unity_actor_hsv.h`, and added a 32-update ring test + non-finite/out-of-range clamp test.

2. **Native memory safety & FFI UB in dev status setter / integration test (`898df0c27`)**
   - `set_battle_status_for_self_check` called `arena.write_bytes(...)` without verifying `arena.is_mapped(actor, BTL_ACTOR_SIZE as usize)` or `BTL_IN_BATTLE != 0`.
   - `abi/actor_hsv.rs` silently truncated `u32` arguments (`status1 as u16`, `stone as u8`, `status2 as u16`).
   - `native/ffx-unity-core/tests/actor_status_tint.rs` declared mismatched `extern "C"` signatures (`update: u32` instead of `i64`; `u16/u8/u16` instead of `u32/u32/u32`).
   - **Fix:** Added mapped-range and `BTL_IN_BATTLE` guards before any write, `u16::try_from`/`u8::try_from` bounds checks in `abi/actor_hsv.rs`, and exact C ABI types in `tests/actor_status_tint.rs`.

3. **Release-build P/Invoke hygiene & C# fail-closed guard (`9661895d1`)**
   - `FfxGame.ActorHsv.cs` declared `[DllImport] ffxu_dev_set_battle_status` outside `#if !FFXU_RELEASE || UNITY_EDITOR`, used `#if FFXU_RELEASE` instead of canonical `#if FFXU_RELEASE && !UNITY_EDITOR`, and did not check `_allowDevBattleWin`.
   - **Fix:** Guarded the `[DllImport]` and field under `#if !FFXU_RELEASE || UNITY_EDITOR`, checked `!_allowDevBattleWin` in `DevSetBattleStatus`, and added an EditMode test verifying fail-closed refusal and P/Invoke isolation.

4. **`ActorStoneLook` interpolation, room-change, F7 mesh-swap, and reserve portrait edge cases (`9661895d1`)**
   - When `previousUpdate == update` (no distinct previous snapshot), `_prev` was empty so `Evaluate` falsely blended from `(1,1,1)` to `curTint` when `blend < 1` and `cut == false`.
   - On room change (`levelChanged` without `leftBattle`), `BeginFrame` cleared `_transitions` but left `_prev` populated with the prior room's shade tints; also fixed `levelChanged` so first-frame initialization (`_lastLevel == ""`) does not wipe pre-loaded `_prev`.
   - On in-place mesh/material swaps (`ClassicLibrary.MeshSwaps`, e.g., F7 Classic↔Remastered hair swaps while a steady shade tint is active), `NearlyEqual` could skip re-writing newly swapped submeshes.
   - In `StateView3D.cs`, `if (reservePortrait)` hit `continue;` before `_stoneLook.Apply(...)`, so a party member swapped out to reserve while tinted/petrified stayed frozen at their last active tint in `BattlePortraits`.
   - **Fix:** Tracked `_hasPrevFrame`, cleared `_prev` on real room changes (`_lastLevel.Length > 0`), added `force` parameter to `ActorStoneLook.Apply` driven by `ActorNode.StoneMeshSwaps != ClassicLibrary.MeshSwaps` (only when non-default, 0 extra work when neutral), and called `_stoneLook.Apply` for `reservePortrait` actors.

5. **Game-truth status combination behavior + self-test gaps (`e5a3475d8`, `d938ba6e4`)**
   - Live verification against `FFX.exe` caught that the lane's `REPORT.md` claim ("Berserk takes priority over Zombie") was inaccurate: the game's `oef2` group 0 part `0x40` alternates 32-update red (Berserk) and green (Zombie) cycles when both are active (`min=(0.563, 0.563, 0.563)`), while Petrify (`flag 8`, second program entry) overrides all tint pulses (`tint=(1,1,1)`). FFXU's direct read of `Ch +0x330/+0x33c/+0x348` matches the real game automatically.
   - **Fix:** Replaced raw `host.TapUpdates` in `StatusTintSelfTest.cs` with `SelfTestInput.TapIfIdle`, removed unused `_shotNeedsTrough`, switched `--battle` parsing to `int.TryParse`, extended smoothness check to `×1/×2/×4/×8`, added live `zombie-berserk` (alternating wave) and `zombie-petrify` (Petrify override) cases, added `--selftest-status-tint=spell` to verify non-status `Ch_SetShadeCol` spell tints + neutral return, and reset the trough capture timer after active enemy attacks in `TickCaptureNatural`.

---

## 2. Correctness & Class Audit

- **Against `upstream/ffx-rust`**:
  - `Ch_DrawMain::shade` (`crates/ffx-chara/src/draw_main.rs:587-626`) multiplies `Ch +0x330/+0x33c/+0x348` (`FADE_SHADE_COL`) by `Ch +0x360` only when `f(0x364) != f(0x360)` (exact `fucompp`) and passes the RGB to `graphicCharacterInstanceSetMeshColor` (`MaterialColour`). Excluding walkmesh light (`+0x36c`) keeps field lighting and sweep references exact.
  - `ClassicSurface.hlsl` (`#if FFX_CHARACTER`) multiplies `(c * _VertexColour * _MaterialColour).rgb * _FfxuActorTint.rgb` before lighting/fog and preserves `_MaterialColour.a` (no `_Emissiveness` on character shaders), matching `PhyreChrLitShader.fx` in both Classic and Remastered.
- **Class coverage**:
  - **HD faces (`c10x`), hair cards (`FFX_CHAR_GLASS` & rebuilt hair), cloth (`ClassicCloth`), held weapons & armour (`MsGetWeaponHandle(n, 0/1)`), monsters**: all share `ClassicCharacter` / `ClassicCloth` and `model.Parts`; all pulse together in both looks.
  - **Petrify**: `HSVPass` + Remastered stone surface unaffected (Petrify sets tint to `(1,1,1)`).
  - **Battle portraits (`BattlePortraits`)**: draw live `StateView3D` renderers via `CommandBuffer.DrawRenderer`, so active battler portraits pulse in sync (confirmed visually in CTB bar); reserve portraits now sync via `_stoneLook.Apply` instead of freezing.
  - **Party picker (`PartyPickerStage`)**: field Triangle menu only (outside battle where battle status pulses do not exist); staged `ClassicLibrary.Instance` models default `_FfxuActorTint` to `(1,1,1,1)` and stay clean.
  - **Resets**: verified on cure (`cure=neutral`), battle exit (`leftBattle`), room change (`levelChanged`), model pooling (`ResetModel`), and F7 (`Pool` + `StoneMeshSwaps`).

---

## 3. Verification & Checks (at `d938ba6e4`)

- **Native**:
  - `tools/native.sh clippy`: **PASS** (0 warnings).
  - `tools/native.sh test linux -p ffx-unity-core --lib`: **638 passed, 0 failed, 2 ignored, 0 skipped** (including 8/8 `actor_hsv` tests).
  - `tools/native.sh test linux -p ffx-unity-core --test actor_status_tint`: **1 passed, 0 failed** (13.06 s; fail-closed dev setter, field saves 7/15/27 neutral, fresh battle neutral, natural Zanarkand Dome Zombie pulse).
  - `tools/native.sh build linux && tools/native.sh install-unity linux`: **PASS** (`ffxu_actor_hsv`, `ffxu_dev_set_battle_status`, `"AHS2"`, `"record not mapped"` verified in installed `.so` and built player `.so`).
- **Unity**:
  - `tools/unity.sh check`: **PASS** (`FFXU compile ok`).
  - `tools/unity.sh test EditMode "StatusTint|ActorStone|ActorHsv|ClassicMaterial|Petrify|HdFace|Portrait|PartyPicker|SelfTestRetapGuard"`: **123 passed, 0 failed, 0 skipped** (including 10/10 `StatusTintTests`: `"AHS2"`/`"AHSV"`, interpolation, single-update no-white-blend, room-change clear, battle-exit clear, `force` mesh-swap rewrite, zero material instancing, `AllocCounter` **0 B/frame** neutral & active pulsing, malformed/truncated/NaN safety, and fail-closed `DevSetBattleStatus` P/Invoke isolation).
  - `tools/unity.sh build linux64`: **PASS** (0 errors).
- **Live on `x-left` (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/zombie-pulse-review`, windowed Vulkan RADV)**:
  - `--selftest-status-tint=all --devsave=7 --battle=6,0,0 --assume-focus` (`20261214-165640-1945820`): **PASS** (0 log-scan errors) — `zombie min=(0.563,1.000,0.563) slots=4 monsterMin=(0.563,1.000,0.563)`; `berserk min=(1.000,0.563,0.563) slots=3`; `curse min=(0.125,0.125,0.125) slots=3`; `zombie-berserk min=(0.563,0.563,0.563) slots=3` (alternating red/green); `zombie-petrify min=(1.000,1.000,1.000) slots=0` (stone active, neutral tint); `speeds=[x1: 185/192 maxJump=0.0060, x2: 191/192 maxJump=0.0226, x4: 187/192 maxJump=0.0408, x8: 178/188 maxJump=0.1473]`; `cure=neutral`.
  - `--selftest-status-tint=spell --devsave=7 --battle=6,0,0 --status-tint-shots=review-spell --assume-focus` (`20261214-164826-1749346`): **PASS** (0 log-scan errors) — live Water Flan `Water` spell shade change `slot=6 peak=(1.094,1.094,1.094)` returned cleanly to neutral.
  - `--selftest-status-tint=natural --devsave=105 --battle=70,0,1 --status-tint-shots=review-natural --assume-focus` (`20261214-165200-1830361`): **PASS** (0 log-scan errors) — natural Fallen Monk Zombie on Yuna `slot=6 min=(0.563,1.000,0.563) max=(1.000,1.000,1.000)`.
- **Sweep 7 15 27 (`x-left`)**:
  - `7: PASS, checkpoint matched=True, mean=9.184, 20.6 s`
  - `15: PASS, checkpoint matched=True, mean=6.889, 23.2 s`
  - `27: PASS, checkpoint matched=True, mean=6.681, 20.6 s`
  - **3/3 PASS; 3 exact map/update matches; median 6.889 / worst 9.184.**

---

## 4. Cost (exclusive A/B on `x-left`, `d938ba6e4`)

Windowed 1861×1024 Remastered, `--exclusive`, `--bench=battle --devsave=7 --battle=6,0,0` (neutral battle):
- **ON (`20261214-165813-1982246`)**: **265.0 fps**, p99 4.72 ms; **main work 3.47 / 4.10 / 4.50 ms**, **render 0.97 / 1.27 / 1.36 ms**, **GPU 2.62 / 3.48 / 3.50 ms** (mean/p95/p99); 342 draws, **1.0 KB GC/frame**
  - `GPU during the run: others 0.5% on average, 1.3% at most (16:58:18 gnome-shell:1.3), over 9 samples; GPU busy 49% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 20% on average, 25% at most`
- **OFF (`--no-status-tint`, `20261214-165840-1982245`)**: **264.1 fps**, p99 4.84 ms; **main work 3.49 / 4.22 / 4.70 ms**, **render 0.97 / 1.28 / 1.38 ms**, **GPU 2.62 / 3.48 / 3.50 ms** (mean/p95/p99); 343 draws, **1.0 KB GC/frame**
  - `GPU during the run: others 0.5% on average, 1.2% at most (16:58:46 gnome-shell:1.2), over 9 samples; GPU busy 50% on average; shader clock 800-1990 MHz, memory clock 100-875 MHz; box CPU busy 21% on average, 26% at most`
- **Delta (ON − OFF)**: main work **−0.02 ms** mean / **−0.12 ms** p95, render **0.00 ms** mean / **−0.01 ms** p95, GPU **0.00 / 0.00 / 0.00 ms**, GC **0.0 KB/frame** (`AllocCounter`: **0 B/frame**), material instances **0**, new shader variants **0**.

---

## 5. Pictures Checked (visually inspected, under `.scratch/zombie-pulse/review-evidence/`, not in git)

- **Zombie (both looks)**: `zombie-remastered-trough.png`, `zombie-classic-trough.png`, `zombie-remastered-wide.png` (Tidus body, HD face, hair, Brotherhood, shield, Dingo, and CTB portraits green; Wakka & Water Flan untouched).
- **Natural Fallen Monk Zombie (both looks)**: `natural-zombie-remastered-trough.png`, `natural-zombie-classic-trough.png` (Yuna body, HD face, hair, cloth sleeves/skirt, ring, staff, and CTB portrait green; KO'd Rikku untouched).
- **Berserk (both looks)**: `berserk-remastered-trough.png`, `berserk-classic-trough.png` (red pulse on body, face, hair, weapons, and CTB portrait).
- **Curse (both looks)**: `curse-remastered-trough.png`, `curse-classic-trough.png` (dark shadow pulse on body, face, hair, weapons, and CTB portrait).
- **Spell `Ch_SetShadeCol` tint**: `spell-shade-remastered.png` (Water Flan brightened mid-cast of `Water` at `(1.094, 1.094, 1.094)`, then returned cleanly to neutral).

---

## 6. Commits & Cleanup

- `83425df3e` Merge branch `ffxu-dev` into `lane/zombie-pulse`
- `898df0c27` `review(zombie-pulse): widen AHS2 ring to 32, guard dev writes and FFI types`
- `9661895d1` `review(zombie-pulse): fix ActorStoneLook edge cases, reserve sync, and tests`
- `e5a3475d8` `review(zombie-pulse): extend StatusTintSelfTest for x8, priorities, and spells`
- `d938ba6e4` `review(zombie-pulse): match game's alternating Berserk+Zombie pulse wave`
- Cleaned both `x-left` and `x-boss` (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/zombie-pulse-review tools/xleft.sh --host <box> clean --all`).

## 7. Follow-ups

- None blocking. Optional polish already noted by the lane: `ColorMask RGB` on subtractive `ClassicEffect.shader` passes so raw RGBA readbacks do not need opaque-alpha fixup on dark-smoke VFX.
