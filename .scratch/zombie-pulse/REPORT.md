ready 01cf07d2c

# B326 `zombie-pulse` — Actor status colour pulses (Zombie, Berserk, Curse, and `Ch_SetShadeCol`)

Owner bug report 2026-12-14 12:44 (build 171, Remastered, 2×, Yunalesca `dome06` map 270):
*"when characters have the zombie status effect, they should have a pulsing kind of effect over their character like the base game"*.

---

## 1. What the base game draws

Verified from `upstream/ffx-rust` (`ffx-battle/src/status.rs`, `ffx-vfx/src/et.rs`, `ffx-vfx/src/op.rs`, `ffx-vfx/src/opus.rs`, `ffx-chara/src/draw_main.rs`), `PhyreChrLitShader.fx` (dumped to WGSL via `ffx-import`), and live `FFX.exe` probes across all 18 statuses + combos on party members, held weapons, monsters, and field saves 7/15/27:

1. `MsStatusEffectCheck(i)` (`0x0079eff0`) runs two separate mechanisms:
   - **Particle/overlay VFX** (`op_et_eff` from `STATUS_EFFECTS` `0x00c423e8`, `STATUS_COUNT_EFFECTS` `0x00c42464`, `STATUS_EFFECTS2` `0x00c42420`): e.g. Zombie dark-red head smoke (`eff=0x2d`), Poison purple bubbles (`0x17`), Berserk mist (`0x1b`), Confuse (`0x1d`), Sleep (`0x18`), Silence (`0x19`), Darkness (`0x1a`), Nul* (`0x10..0x13`), Regen (`0x0c`), Auto-Life (`0x26`), Shell/Protect/Reflect hit flashes (`flags=0x14`). FFXU already drew these through its effect pass.
   - **Per-character model colour / HSV look** via `MsGetStatusLook(i)` (`0x0079e7c0`) → `op_et_astatus_effect_change(chr, look)` (`0x007faed0`), which drives battle oef2 group 0 part `0x40` (unit ID `0x60004000 + et_chr_index`):
     - **Zombie** (`BtlChr +0x606` bit 1, look bit 1 → flag `2`), **Berserk** (`+0x606` bit 9, look bit 4 → flag `1`), and **Curse** (`+0x616` bit 10, look bit `0x20` → flag `4`) all run `opu_rgba_en` → `opus_chara_status_rgb_set(chr, weapons=1)` → `Ch_SetShadeColEffect(chr, r, g, b)` → `Ch +0x330/+0x33c/+0x348` (`FADE_SHADE_COL`) → `Ch_DrawMain::shade` → `graphicCharacterInstanceSetMeshColor` (`MaterialColour` in `PhyreChrLitShader.fx`, multiplied into the lit surface albedo on the character **and** its held weapons, and on monsters too).
     - Each drives a smooth 32-update (~1.07 s at 30 Hz) triangle wave between neutral `(1.0, 1.0, 1.0)` and its trough:
       - **Zombie**: green `(0.5625, 1.0, 0.5625)`
       - **Berserk**: red `(1.0, 0.5625, 0.5625)` (takes priority over Zombie)
       - **Curse**: dark shadow `(0.125, 0.125, 0.125)` (colour-only; has no particle VFX at all)
     - **Petrify** (`+0xdce != 0`, look bit 2 → flag `8`) uses `op_chara_hsv` → `graphicEnableHSV`/`graphicSetHSVParam` (`HSVPass`) while leaving `Ch +0x330/+0x33c/+0x348` at `(1, 1, 1)` (takes priority over Zombie/Berserk/Curse). Already restored in B193.
     - The same `Ch +0x330/+0x33c/+0x348` (`FADE_SHADE_COL`) and `Ch +0x360` (`FADE_SHADE`) fields are also written by 91 magic DLLs (`Ch_SetShadeCol`), `opus_chara_rgba_set`, and cutscene scripts (`Native_5015_ChrSetShadeColor`).

How we got Zombie on a party member:
- **Naturally**: developer save `--devsave=105`, Zanarkand Dome Fallen Monk encounter `--battle=70,0,1` (`dome00_01`: three Fallen Monks who inflict Zombie via Zombie Attack; verified in both `actor_status_tint` native test and `--selftest-status-tint=natural` live player run).
- **Deterministically for full-matrix stills/clips/speed verification**: fail-closed dev-self-test-only `ffxu_dev_set_battle_status` (refused unless both `ffxu_enable_dev_battle_win` latched at start and `--selftest-status-tint` arg present, compiled out under `FFXU_RELEASE`), calling the game's own `op_et_astatus_effect_off` + `MsStatusEffectCheck` on the game main thread in Besaid daylight battle `--devsave=7 --battle=6,0,0`.

---

## 2. Why FFXU lost it

- `ClassicMaterials.cs:261` sets `_MaterialColour` once when loading a material and never updates it per frame from `Ch_DrawMain::shade`.
- `ActorStoneLook.cs` (B193) only read `HSVPass` (`graphicEnableHSV`/`graphicSetHSVParam`) and Petrify flags; it never read `Ch +0x330/+0x33c/+0x348` (`FADE_SHADE_COL`) or `Ch +0x360` (`FADE_SHADE`).
- Therefore **both Classic and Remastered** dropped every `Ch_SetShadeCol` / `astatus` colour pulse (Zombie green, Berserk red, Curse dark, and spell/script character shade colours). Remastered HD faces (B158), party hair/strands (B225/B245/B305), and cloth (B208) all share `ClassicCharacter.shader` / `ClassicCloth.shader` (`ClassicSurface.hlsl` `#if FFX_CHARACTER`) and live on `model.Parts`, so once `_FfxuActorTint` is applied via `MaterialPropertyBlock` (preserving existing block properties), every Remastered and Classic part pulses together automatically.

---

## 3. The fix (general class)

- **Native (`native/ffx-unity-core/src/actor_hsv.rs`, `abi/actor_hsv.rs`, `game.rs`, `native/include/ffx_unity_actor_hsv.h`)**:
  - Upgraded the `ffxu_actor_hsv` wire format from `"AHSV"` (20 B/entry) to **`"AHS2"`** (32 B/entry), adding `FLAG_TINT_ACTIVE = 16` and 3 `f32` RGB shade-tint floats.
  - **Zero new hooks**: reads `Ch +0x330/+0x33c/+0x348` (`FADE_SHADE_COL`) directly from live `g_ChrArray`, multiplied by `Ch +0x360` only when `Ch +0x360 != +0x364` (exact `Ch_DrawMain::shade` `fucompp` rule). Deliberately excludes walkmesh light (`Ch +0x36c`), so neutral field/battle actors stay `(1, 1, 1)` and emit **0 bytes**.
  - Bumped the per-update ring buffer `KEPT` from 4 to 8 so ×4 speed interpolation always finds exact `previousUpdate`.
  - Added fail-closed `ffxu_dev_set_battle_status` for `--selftest-status-tint`.
- **Shaders (`ClassicCharacter.shader`, `ClassicCloth.shader`, `ClassicSurface.hlsl`)**:
  - Added `_FfxuActorTint("Game actor shade colour (lane B326)", Vector) = (1,1,1,1)` under `#if FFX_CHARACTER`.
  - Multiplied `albedo` by `_FfxuActorTint.rgb` (`float3 albedo = (c * _VertexColour * _MaterialColour).rgb * _FfxuActorTint.rgb;`) before lighting/fog, matching `PhyreChrLitShader.fx` while preserving `_MaterialColour.a` (lenses/hair cards) and covering bodies, HD faces, hair/strands, cloth, monsters, and held weapons in both Classic and Remastered.
- **Unity runtime (`FfxGame.ActorHsv.cs`, `ActorStoneLook.cs`, `StateView3D.cs`)**:
  - Backward-compatible `"AHS2"` / `"AHSV"` parser in `ActorStoneLook`.
  - `Read(game, decoded, update, previousUpdate)` swaps cached previous update when consecutive (0 extra native calls) or fetches exact `previousUpdate` from the 8-update ring when frames skip updates at ×2/×4.
  - `Evaluate` linearly interpolates `prevTint → curTint` by `view.Alpha` (including smooth return to/from omitted neutral `(1, 1, 1)` frames; snaps on `cut: true`), eliminating 30 Hz steps across ×1–×4.
  - `Apply` writes `_FfxuActorTint` via `MaterialPropertyBlock` (preserving existing properties like `_AlphaThreshold`/`_FfxuFade`) only when changed — **zero per-frame MPB/GPU work when neutral**. Resets cleanly on cure, battle exit, and model pooling (`ResetModel`).
  - Added `--no-status-tint` diagnostic flag (before shots & A/B cost checks).
- **Why not Lua**: This sits inside the per-frame C++/Rust `g_ChrArray` snapshot reader (`actor_hsv.rs`) and `ClassicSurface.hlsl` character shader / `StateView3D` `MaterialPropertyBlock` loop, which runs every render frame across all character parts and requires direct HLSL shader property binding and zero-allocation native memory reads.

---

## 4. Status table (all statuses checked)

| Status | Base game body/weapon shade colour (`Ch +0x330/+0x33c/+0x348`) | Base game HSV / VFX | FFXU before | FFXU after (Classic & Remastered) |
|---|---|---|---|---|
| **Zombie** | Green pulse `(1,1,1) ↔ (0.5625,1,0.5625)` (32-upd triangle) on body, held weapons, monsters | Dark-red head smoke (`eff=0x2d`) | Smoke only; **no green body/weapon pulse** | Smooth green pulse on body, HD face, hair, cloth, held weapons & monsters + head smoke |
| **Berserk** | Red pulse `(1,1,1) ↔ (1,0.5625,0.5625)` on body, held weapons, monsters | Rage mist (`eff=0x1b`) | Mist only; **no red body/weapon pulse** | Smooth red pulse on body, HD face, hair, cloth, held weapons & monsters + mist |
| **Curse** | Dark shadow pulse `(1,1,1) ↔ (0.125,0.125,0.125)` on body, held weapons, monsters | None (colour-only) | **Completely invisible on model** | Smooth dark shadow pulse on body, HD face, hair, cloth, held weapons & monsters |
| **Petrify** | Neutral `(1,1,1)` | `HSVPass` desat/value (`op_chara_hsv`) + B193 Remastered stone | Worked (B193) | Unchanged (neutral tint + B193 HSV/stone) |
| **Zombie + Berserk** | Red pulse `(1,1,1) ↔ (1,0.5625,0.5625)` (Berserk priority) | Both VFX | Missing pulse | Smooth red pulse matching base game priority |
| **Zombie + Petrify** | Neutral `(1,1,1)` (Petrify overrides tint) | Stone `HSVPass` | Worked | Unchanged (stone HSV + neutral tint) |
| **Poison** | Neutral `(1,1,1)` | Purple bubbles (`eff=0x17`) | Bubbles | Unchanged (neutral tint + bubbles) |
| **Confuse / Sleep / Silence / Darkness** | Neutral `(1,1,1)` | Status overhead VFX (`0x1d/0x18/0x19/0x1a`) | Overhead VFX | Unchanged |
| **Shell / Protect / Reflect** | Neutral `(1,1,1)` | Hit-flash overlay VFX (`flags=0x14`) | Hit-flash VFX | Unchanged |
| **Haste / Slow** | Neutral `(1,1,1)` | Animation speed change | Animation speed | Unchanged |
| **Regen / Auto-Life / Doom** | Neutral `(1,1,1)` | Particle/counter VFX (`0x0c/0x26`/countdown) | Particle/counter VFX | Unchanged |

---

## 5. Pictures and 60 fps clips (all visually inspected)

All files under `.scratch/zombie-pulse/evidence/` (not in git):
- **Zombie (Remastered & Classic, Besaid daylight `--devsave=7 --battle=6,0,0`)**:
  - 60 fps pulse clips (1860×1024, 75 frames = 1.25 s, >1 full pulse cycle):
    - `.scratch/zombie-pulse/evidence/zombie-remastered-pulse.mp4` (`R/G` oscillates smoothly `1.183 → 0.771 → 1.177 → 0.819`)
    - `.scratch/zombie-pulse/evidence/zombie-classic-pulse.mp4` (`R/G` oscillates smoothly `1.144 → 0.772 → 1.127 → 0.825`)
  - Trough vs Peak & Wide stills:
    - `.scratch/zombie-pulse/evidence/shots/zombie-remastered-trough.png` (vivid green on Tidus body, HD face, hair, shield, sword)
    - `.scratch/zombie-pulse/evidence/shots/zombie-remastered-peak.png` (near-neutral peak)
    - `.scratch/zombie-pulse/evidence/shots/zombie-remastered-wide.png` (both Tidus and Dingo pulsing green; Wakka & Flan untouched)
    - `.scratch/zombie-pulse/evidence/shots/zombie-classic-trough.png`, `zombie-classic-peak.png`, `zombie-classic-wide.png`
  - Before (`--no-status-tint`):
    - `.scratch/zombie-pulse/evidence/shots-before/before-zombie-remastered-trough.png`, `before-zombie-classic-trough.png` (smoke only, zero green tint)
- **Natural Fallen Monk Zombie (`--devsave=105 --battle=70,0,1`, Zanarkand Dome)**:
  - `.scratch/zombie-pulse/evidence/shots-natural/natural-zombie-classic-trough.png` (Yuna body, face, cloth sleeves/skirt & staff pulsing green; Rikku normal)
  - `.scratch/zombie-pulse/evidence/shots-natural/natural-zombie-remastered-trough.png`, `natural-zombie-remastered-wide.png`
- **Berserk (Remastered & Classic, Besaid daylight)**:
  - `.scratch/zombie-pulse/evidence/shots/berserk-remastered-trough.png` (red pulse `(1.0, 0.586, 0.586)` across body, face, hair, weapon)
  - `.scratch/zombie-pulse/evidence/shots/berserk-classic-trough.png`
- **Curse (Remastered & Classic, Besaid daylight)**:
  - `.scratch/zombie-pulse/evidence/shots/curse-remastered-trough.png` (dark shadow pulse `(0.180, 0.180, 0.180)` across body, face, hair, weapon)
  - `.scratch/zombie-pulse/evidence/shots/curse-classic-trough.png`

---

## 6. Tests & checks

- **Native**:
  - `tools/native.sh clippy`: **PASS** (0 warnings).
  - `tools/native.sh test linux -p ffx-unity-core --lib actor_hsv`: **7/7 PASS** (including `"AHS2"` Zombie/Berserk/Curse + active shade fade, 8-update ring, fail-closed flag parser).
  - `tools/native.sh test linux -p ffx-unity-core --test actor_status_tint`: **1/1 PASS** in 13.09 s (verifies `ffxu_dev_set_battle_status` fails closed, field saves 7/15/27 emit 0 tinted slots, fresh battle emits 0 tinted slots, and natural Fallen Monk `70,0,1` Zombie emits green `"AHS2"` pulse).
  - `tools/native.sh build linux && tools/native.sh install-unity linux`: **PASS** (`ffxu_actor_hsv`, `ffxu_dev_set_battle_status`, `"AHS2"` verified in installed `.so`).
- **Unity**:
  - `tools/unity.sh check`: **PASS** (0 errors).
  - `tools/unity.sh test EditMode "StatusTint|PetrifyLook"`: **13/13 PASS** (`StatusTintTests` 5/5, `PetrifyLookTests` 8/8 — tests `"AHS2"` decoding, legacy `"AHSV"`, 5-point sub-update interpolation + neutral omission + cut snap, battle-exit clear, `_FfxuActorTint` shader declarations & MPB preservation; fails without `_FfxuActorTint`/`"AHS2"`).
  - `tools/unity.sh test EditMode "Status|Petrify|BattleModel|HdFace|Hair"`: **108 passed, 0 failed** (18 pre-existing ignored).
  - `tools/unity.sh build linux64`: **PASS** (0 errors).
- **Live player (`x-left`, windowed Vulkan RADV)**:
  - `--selftest-status-tint=all --devsave=7 --battle=6,0,0 --status-tint-shots=shots --assume-focus`: **PASS** (`zombie min=(0.563,1.000,0.563) slots=4 monsterMin=(0.563,1.000,0.563)`; `berserk min=(1.000,0.563,0.563) slots=3`; `curse min=(0.125,0.125,0.125) slots=3`; `speeds=[x1: 181/187 smoothSteps, x2: 191/192 smoothSteps, x4: 188/193 smoothSteps]`; `cure=neutral`; 0 log-scan errors).
  - `--selftest-status-tint=all --no-status-tint --devsave=7 --battle=6,0,0`: **PASS** (0 log-scan errors).
  - `--selftest-status-tint=natural --devsave=105 --battle=70,0,1`: **PASS** (Yuna slot=6 natural Zombie `min=(0.563,1.000,0.563) max=(1.000,1.000,1.000)`, 0 log-scan errors).

---

## 7. Cost (flat when no status is up)

Measured on `x-left` (`AMD Radeon RX 5700 XT`, RADV NAVI10 Vulkan, 1861×1024 windowed, `--exclusive`, Remastered, Besaid battle `--bench=battle --devsave=7 --battle=6,0,0`, no status active):

- **Status tint ON** (`20261214-160104-627521`):
  - **263.6 fps**, p99 4.77 ms; **main work 3.49 / 4.18 / 4.62 ms**, **render 0.98 / 1.28 / 1.36 ms**, **GPU 2.62 / 3.48 / 3.50 ms** (mean/p95/p99); **1.0 KB GC/frame**
  - `GPU during the run: others 0.5% on average, 1.1% at most (16:01:16 gnome-shell:1.1), over 9 samples; GPU busy 48% on average; shader clock 800-1515 MHz, memory clock 100-875 MHz; box CPU busy 20% on average, 26% at most`
- **Status tint OFF (`--no-status-tint`)** (`20261214-155108-395451`):
  - **264.1 fps**, p99 4.71 ms; **main work 3.50 / 4.18 / 4.65 ms**, **render 0.97 / 1.29 / 1.36 ms**, **GPU 2.63 / 3.47 / 3.49 ms** (mean/p95/p99); **1.0 KB GC/frame**
  - `GPU during the run: others 0.6% on average, 1.3% at most (15:56:38 gnome-shell:1.3), over 9 samples; GPU busy 48% on average; shader clock 800-1335 MHz, memory clock 100-875 MHz; box CPU busy 20% on average, 26% at most`
- **Delta (ON − OFF)**: main work **−0.01 ms**, render **+0.01 ms**, GPU **−0.01 ms**, GC **0.0 KB/frame** (flat within noise).

---

## 8. Sweep 7 15 27

`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/zombie-pulse tools/xleft.sh --host x-left sweep 7 15 27`:
- `7: PASS, checkpoint matched=True, mean=9.258, 24.4 s`
- `15: PASS, checkpoint matched=True, mean=6.897, 26.4 s`
- `27: PASS, checkpoint matched=True, mean=6.681, 25.7 s`
- **3/3 self-checks PASS; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: 6.897 / 9.258.**

---

## 9. Cleanup, leftovers & follow-ups

- **Test boxes**: both `x-left` (`Removed /data/shared/ffxu-runs/zombie-pulse (1.3G)`) and `x-boss` cleaned with `clean --all`.
- **Leftovers on disk (ignored, not in git)**: `.scratch/zombie-pulse/evidence/` (cited stills & 60 fps MP4 clips), `.scratch/zombie-pulse/{STATE.md,cost-and-sweep.log,cost-on-clean.log,run-all3.log,run-before2.log,run-natural2.log,unity-editmode-wide.log}`, `.scratch/xleft/`, `.scratch/sweep/`.
- **Follow-ups**:
  - None blocking. Optional polish noted during screenshot inspection: subtractive-blend status VFX (`ClassicEffect.shader`, `BlendOp RevSub`) also subtract from the swapchain alpha channel (invisible on screen, only visible in raw RGBA screenshot readbacks); `StatusTintSelfTest` already forces opaque alpha on saved PNGs, and a tiny `ColorMask RGB` on subtractive effect passes could make raw RGBA captures match displays too.

---

## 10. Owner check

try in build NNN: get Zombie (e.g. Yunalesca's Hellbiter or Zanarkand Dome Fallen Monks), Berserk (Spectral Keeper), or Curse on a party member in both Remastered and Classic at 1× and 2×/4× — the character (body, HD face, hair, cloth, and held weapon) should smoothly pulse green for Zombie, red for Berserk, and dark shadow for Curse, and return cleanly to normal when cured or after battle.
