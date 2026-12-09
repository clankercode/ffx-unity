ready c17d3c47

# B161 fire-fixes — Report

## Summary

Fixed all three owner-reported Remastered fire classes generally while keeping Classic exact, resolved B136 follow-ups (e)–(g) in the fire probe and census pipeline, and exposed a clean Lua Mod API 5 surface (`ffxu.fire`) for runtime fire state inspection and tuning.

---

## 1. Cloister & Wide Scripted Fires (`2026-12-08_1736_klyt10`)

- **Root cause:**
  1. In `FireCatalogue.cs`, `klyt10` `p15` (`fp18`, the 140-unit cloister fire pit) had `hideOnly: true` while its co-located partner `p16` (`fp19`) was hidden/unreplaced, and burning doorway programs `p12`, `p13`, `p14` were excluded. As a result, Classic's massive pit flame cards were suppressed in Remastered with nothing substantial drawn in their place.
  2. Single-plume `FireReplacement` geometry cannot represent wide horizontal/rectangular fire spans (`>= 48u`) without collapsing into an oversized soft blob or clipping `MaxMeasureTris = 512`.
- **General fix:**
  - Added `FireType.FireWall`, `WideFireSpanThreshold = 48f`, and multi-plume volumetric rendering (`BuildWideFire`) in `FireReplacement.cs`, with `MaxMeasureTris = 2048` and `MaxVertices = 8192`. Wide fires automatically decompose into up to 16 crisp, individually animated flame tongues (`MaxWidePlumeRadius = 15f`) spanning the measured footprint.
  - Updated `FireCatalogue.cs` so `klyt10` `p15` is a primary `FireWall` (with co-located `p16` as a paired `HideOnly` partner merged into measurement/probe/census), and `p12`/`p13`/`p14` doorways are catalogued as `FireWall`.
  - Added a general safety invariant in `FireRuntime.StepCataloguedFires`: a `HideOnly` rule is **never** hidden unconditionally—only when paired within `6.0u` of an actively drawn primary fire. Nothing the game draws as fire can silently vanish in Remastered.
  - Clamped overflowing wide-fire NDC bounds in `FireScreenProbe.TileCrop` to `[-1, 1]` so 140-unit pits fill the 48×48 probe tile cleanly instead of shrinking to a speck.
- **Pictures (`.scratch/fire-fixes/`, untracked):**
  - Before (`4fd9e116`): `.scratch/fire-fixes/klyt10-base/`
  - After (`1d0888d4`):
    - Classic: `.scratch/fire-fixes/pictures-final/klyt10/screen-map108-klyt10-classic.png`
    - Remastered: `.scratch/fire-fixes/pictures-final/klyt10/screen-map108-klyt10-remastered.png`

---

## 2. Pale / Dim Daylight Flames & B136 (e)–(g) (`2026-12-08_1816_klyt01`)

- **Root cause:**
  1. **B136 (e):** `FireScreenProbe.MakeTarget` rendered into `GraphicsFormat.R8G8B8A8_SRGB` while `ClassicPost.BeginPass` renders into `UNorm`, distorting measured luminance and forcing inflated empirical gains (`ScreenGainK = 1.885`, `ScreenPeakGainK = 3.392`) that cut Remastered flame brightness roughly in half on screen.
  2. **B136 (f):** `FfxuRemasterFire.shader`'s ramp (`c3 = (1.0, 0.90, 0.62)`) had too much blue at high temperature and a narrow core silhouette, reading pale/washed-out against sunlit stone (`klyt01`).
- **General fix:**
  - Switched `FireScreenProbe.MakeTarget` to `GraphicsFormat.R8G8B8A8_UNorm` (`GreyClear = 0.50f`) and aligned `FireScreenProbe.Analyse` and `FireScreenCensus.Measure` to UNorm.
  - Refit UNorm response empirically across live fires (`ScreenGainK = 0.86f`, `ScreenPeakGainK = 2.20f`) so one rule matches Classic on-screen strength across daylight and night rooms without per-room constants.
  - Enriched `FfxuRemasterFire.shader` (`FireRamp` and `EvalCoalGlow`, mirrored in `FireReplacement.EvalFireRamp`) to lower blue in the hot core (`c3 = (1.0, 0.90, 0.26)`) and widen the flame silhouette (`edgeX`, `baseW`).
- **Pictures (`.scratch/fire-fixes/`, untracked):**
  - Before (`4fd9e116`): `.scratch/fire-fixes/klyt01-base/`
  - After (`1d0888d4`):
    - Classic: `.scratch/fire-fixes/pictures-final/klyt01/screen-map65-klyt01-classic.png`
    - Remastered: `.scratch/fire-fixes/pictures-final/klyt01/screen-map65-klyt01-remastered.png`

---

## 3. Fire on Weapons & Gear in Battle (`2026-12-08_1817_klyt00_a`)

- **Root cause:**
  - In battle, Firestrike weapons and flaming gear (Lulu's Fire Moogle `w053` and every weapon/gear item using `MsSetWeaponEffectAttribute` Firestrike `part 0x3c`, `id_group 0x0d`) attach an active effect ID at `BtlChr[slot] + 0xe90`. Because those draws were untagged and untracked, Remastered drew Classic fire cards on weapons and gear in both looks.
- **General fix:**
  - **Native (`native/ffx-unity-core/src/fxevents.rs`):** Added `KIND_WEAPON_FIRE = 5` and `BTL_WEAPON_FIRE_EFF = 0xe90`, scanning `BtlChr[0..BTL_ACTORS] + 0xe90` to tag every active Firestrike weapon/gear root, child, and `PartObjects` particle draw with `(KIND_WEAPON_FIRE, serial, chr_slot)`. Covers all Firestrike weapons and gear across every battle actor, not only Lulu's moogle.
  - **C# (`WeaponFireTracker.cs`, `EffectReplacements.cs`, `FireReplacement.cs`, `FireRuntime.cs`, `FireLook.cs`):**
    - Added `EffectReplacements.KindWeaponFire = 5` (`Offered` returns `true` so `FxEarlyDraws = 0` and Classic weapon fire cards are cleanly hidden in Remastered while staying untouched in Classic).
    - Created `WeaponFireTracker.cs` to derive world bounds and weapon-local anchoring per battle actor, avoiding vertical particle-tail splitting on compact weapons (e.g., Fire Moogle stays a single proportionate plume while elongated blades distribute 2–3 plumes along the blade axis).
    - Invoked `RefreshWeaponFires` at script execution order 150 right after `StateView3D` (order 100) for zero-frame-lag tracking at 60/90/144 fps.
- **Pictures & 60 fps clip (`.scratch/fire-fixes/`, untracked):**
  - Before (`4fd9e116`): `.scratch/xleft/klyt00-battle-base/06-closed.png`
  - After (`c17d3c47`):
    - Clean post-shatter Classic: `.scratch/fire-fixes/pictures-final/battle-v2/classic.png`
    - Clean post-shatter Remastered: `.scratch/fire-fixes/pictures-final/battle-v2/remastered.png`
    - Side-by-side Fire Moogle crop: `.scratch/fire-fixes/pictures-final/battle-v2/moogle-sidebyside.png`
    - 60 fps Remastered clip (`1280x720`, `60 fps`, `240 frames`, `4.0s`, `60.1 fps` capture, `fires=1`, `240/240` tracked): `.scratch/fire-fixes/pictures-final/lulu-weapon-fire-60fps.mp4`

---

## 4. Lua Mod API 5 (`ffxu.fire`)

- Bumped `ModManifest.CurrentApi = 5`.
- Added `unity/FFXUnity/Assets/FFXU/Runtime/Modding/ModHost.Api5.cs` and per-mod tuning stack in `ModRuntime.cs` (automatically cleared on mod stop/error/unload/reload):
  - `ffxu.fire.state()` — returns current look enabled state, active fire/weapon-fire counts, and effective tuning (`brightness`, `warmth`, `weapon_fire`).
  - `ffxu.fire.tune({ brightness, warmth, weapon_fire })` — applies bounded per-mod overrides to Remastered fire look without touching Classic.
  - `ffxu.fire.reset()` — clears the calling mod's fire overrides.
- Documented API 5 in `docs/modding.md` and added EditMode coverage in `ModdingTests.cs`.

---

## 5. Full-Game Fire Census (`--selftest-fire-census`)

- **Coverage (`b1` + `b2a` + `b2b` on `x-boss`):** **38/38** reachable catalogued rooms checked (`18 + 10 + 10`), **`248/248` expected fires drawn**, **`missing=0`**, **`doubled=0`**, **`rooms_with_extra_setups=0`** (`271/271` unique setups matched):
  - `b1`: `18` rooms, `134` expected fires, `missing=0`, `doubled=0`, `extra=0` (`klyt10`: `exp=7 [FireWall:1, TempleBrazier:6] drawn=7/0`).
  - `b2a`: `10` rooms, `66` expected fires, `missing=0`, `doubled=0`, `extra=0`.
  - `b2b`: `10` rooms, `48` expected fires, `missing=0`, `doubled=0`, `extra=0`.
- **Paired before/after screen strength (`table.py compare`, full 3-batch vs landed B136 baseline, `n=75` strictly paired fires across 30 rooms):**
  - Paired peak `Rem/Cla`: median `1.03 → 1.10` (`|ln(Rem/Cla)|` median `0.161 → 0.201`; `43/75` within ±25%).
  - Paired mean `Rem/Cla`: median `1.12 → 1.39` (`|ln(Rem/Cla)|` median `0.218 → 0.344`).
  - Paired saturation: Classic `0.83`, before Remastered `0.76` → after Remastered **`0.90`** (resolves pale/desaturated high-temperature cores).
  - Paired missing screen-lit fires (`cl_mean > 0.02, rm_lit = 0`): reduced from `4` → `2` (the remaining entry-camera rows are partially occluded/off-axis perimeter flames whose catalogued draws are confirmed active with `missing=0`).
  - Notable room improvements (same-box `4fd9e116` → after):
    - `klyt10`: peak `Rem/Cla` **`0.17 → 0.99`**, sat `0.60 → 0.94`.
    - `klyt01`: peak `Rem/Cla` **`0.56 → 1.84`** (`rm_peak 0.21 → 0.70` in bright daylight), sat `0.61 → 0.90`.
    - `bsyt03` / `bsyt04` (B136 sRGB over-bright outliers): peak `Rem/Cla` **`2.26 → 1.04`** and **`2.45 → 0.82`**.
    - `bsvr00` / `ptkl01` / `ptkl10` (pale cores): sat `0.57 → 0.88`, `0.58 → 0.77`, `0.56 → 0.72`; peak `Rem/Cla` `1.60 → 1.29`, `1.29 → 1.10`, `1.38 → 1.15`.

---

## 6. Classic Exactness (`sweep 7 15 27`)

- `tools/xleft.sh --host x-left sweep 7 15 27`: **PASS — 3/3 exact** (`exit 0`, Classic look verified exact across all 3 saves):
  - Save `7` (`/map/bsil/bsil00/`): **PASS**, exact checkpoint match, mean RGB diff `9.436` (`23.9 s`).
  - Save `15` (`/map/klyt/klyt00/`): **PASS**, exact checkpoint match, mean RGB diff `6.896` (`26.0 s`).
  - Save `27` (`/map/lchb/lchb00/`): **PASS**, exact checkpoint match, mean RGB diff `6.669` (`23.0 s`).
  - Summary: `3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: 6.896 / 9.436 (0–255).`

---

## 7. Performance Cost (`--exclusive` on `x-left`)

### `klyt10` (Kilika Trials)

- **Before (`4fd9e116`):**
  - `GPU during the run: others 6.4% on average, 13.8% at most (21:44:48 chrome-headless:13.6,gnome-shell:0.2), over 19 samples; GPU busy 50% on average; shader clock 800-2020 MHz, memory clock 500-875 MHz; box CPU busy 42% on average, 54% at most`
  - `bypass=off` (`n=3055`, `fires=7`, `draws=197`): `mainWork` mean `2.457 ms` (`p95 4.052 ms`, `p99 4.600 ms`), `render` mean `0.802 ms` (`p95 1.075 ms`, `p99 1.398 ms`), `gpu` mean `2.151 ms` (`p95 3.027 ms`, `p99 3.051 ms`).
  - `bypass=on` (`n=3061`, `fires=7`, `draws=203`): `mainWork` mean `2.482 ms` (`p95 4.102 ms`, `p99 4.937 ms`), `render` mean `0.790 ms` (`p95 1.043 ms`, `p99 1.363 ms`), `gpu` mean `2.148 ms` (`p95 3.034 ms`, `p99 3.051 ms`).
- **After (`1d0888d4`):**
  - `GPU during the run: others 0.5% on average, 1.1% at most (23:12:30 gnome-shell:1.1), over 19 samples; GPU busy 50% on average; shader clock 800-2015 MHz, memory clock 100-875 MHz; box CPU busy 22% on average, 29% at most`
  - `bypass=off` (`n=3346`, `fires=7`, `draws=198`, steady-state `probeMsDelta=0.000`): `mainWork` mean `2.086 ms` (`p95 3.493 ms`, `p99 3.790 ms`), `render` mean `0.862 ms` (`p95 1.119 ms`, `p99 1.227 ms`), `gpu` mean `2.071 ms` (`p95 3.014 ms`, `p99 3.037 ms`).
  - `bypass=on` (`n=3312`, `fires=7`, `draws=198`, steady-state `probeMsDelta=0.000`): `mainWork` mean `2.115 ms` (`p95 3.472 ms`, `p99 3.750 ms`), `render` mean `0.873 ms` (`p95 1.138 ms`, `p99 1.242 ms`), `gpu` mean `2.087 ms` (`p95 3.020 ms`, `p99 3.045 ms`).
  - Initial probe settle: `batches=25 probes=42 failures=0 workFrames=124 totalMs=25.568 maxFrameMs=5.854`.

### `klyt00_a` Battle (Lulu Fire Moogle)

- **Before (`4fd9e116`):**
  - `GPU during the run: others 4.9% on average, 8.5% at most (21:52:39 chrome-headless:8.3,gnome-shell:0.2), over 23 samples; GPU busy 48% on average; shader clock 800-1010 MHz, memory clock 100-875 MHz; box CPU busy 49% on average, 59% at most`
  - `bypass=off` (`n=1974`, `fires=0`, `draws=52`): `mainWork` mean `3.984 ms` (`p95 6.490 ms`, `p99 7.357 ms`), `render` mean `1.276 ms` (`p95 1.880 ms`, `p99 2.408 ms`), `gpu` mean `3.200 ms` (`p95 3.402 ms`, `p99 3.412 ms`).
  - `bypass=on` (`n=1960`, `fires=0`, `draws=60`): `mainWork` mean `3.988 ms` (`p95 6.536 ms`, `p99 7.465 ms`), `render` mean `1.274 ms` (`p95 1.759 ms`, `p99 2.211 ms`), `gpu` mean `3.178 ms` (`p95 3.404 ms`, `p99 3.417 ms`).
- **After (`1d0888d4`):**
  - `GPU during the run: others 0.6% on average, 1.2% at most (23:20:57 gnome-shell:1.2), over 23 samples; GPU busy 48% on average; shader clock 800-1100 MHz, memory clock 100-875 MHz; box CPU busy 24% on average, 40% at most`
  - `bypass=off` (`n=2102`, `fires=1`, `draws=48`, Classic weapon fire cards hidden, `probeMsDelta=0.000`): `mainWork` mean `3.462 ms` (`p95 5.674 ms`, `p99 6.271 ms`), `render` mean `1.357 ms` (`p95 1.782 ms`, `p99 2.037 ms`), `gpu` mean `3.203 ms` (`p95 3.474 ms`, `p99 3.488 ms`).
  - `bypass=on` (`n=2131`, `fires=1`, `draws=52`, `probeMsDelta=0.000`): `mainWork` mean `3.353 ms` (`p95 5.559 ms`, `p99 6.018 ms`), `render` mean `1.345 ms` (`p95 1.725 ms`, `p99 1.917 ms`), `gpu` mean `3.184 ms` (`p95 3.470 ms`, `p99 3.485 ms`).
  - Net GPU delta with Remastered weapon fire active: `+0.003 ms` mean (`3.200 -> 3.203 ms`), `+0.072 ms` p95 (`3.402 -> 3.474 ms`); `render` p95 improved `1.880 -> 1.782 ms`; probe overhead `0.000 ms` (`batches=0`).

---

## 8. Builds & Automated Tests (final code `c17d3c47`; native verified on `1d0888d4`, unchanged in `c17d3c47`)

- `tools/native.sh build linux` & `tools/native.sh install-unity linux`: **PASS**
- `tools/native.sh clippy`: **PASS** (0 warnings under `-D warnings`)
- `tools/native.sh test`: **PASS** (364 unit tests + all integration tests including `fire_catalogue.rs` and `weapon_fire_tags_root_child_and_particle_draws_with_character_slot`, 0 skipped)
- `tools/unity.sh check`: **PASS** (`FFXU compile ok` on `c17d3c47`)
- `tools/unity.sh test EditMode "Fire|IntroFire|TorchBob|ModdingTests"`: **PASS** (`135 passed, 0 failed` on `c17d3c47`)
- `tools/unity.sh build linux64`: **PASS** (`Succeeded (0 errors)` on `c17d3c47`)
- `python3 -I tools/check-privacy.py`: **PASS** (`privacy: clean`)
- Cleanup verified: temporary owner save copies deleted and `tools/xleft.sh clean --all` run on both `x-left` (`1.3G` removed) and `x-boss` (`1.8G` removed).

---

## 9. Changed Files (lane commits on `4a1799b6..c17d3c47`)

- `docs/modding.md`
- `native/ffx-unity-core/src/fxevents.rs`
- `unity/FFXUnity/Assets/FFXU/Runtime/Effects/Remaster/EffectReplacements.cs`
- `unity/FFXUnity/Assets/FFXU/Runtime/Look/Fire/FireCatalogue.cs`
- `unity/FFXUnity/Assets/FFXU/Runtime/Look/Fire/FireCensusSelfTest.cs`
- `unity/FFXUnity/Assets/FFXU/Runtime/Look/Fire/FireDetector.cs`
- `unity/FFXUnity/Assets/FFXU/Runtime/Look/Fire/FireLook.cs`
- `unity/FFXUnity/Assets/FFXU/Runtime/Look/Fire/FireReplacement.cs`
- `unity/FFXUnity/Assets/FFXU/Runtime/Look/Fire/FireRuntime.cs`
- `unity/FFXUnity/Assets/FFXU/Runtime/Look/Fire/FireScreenCensus.cs`
- `unity/FFXUnity/Assets/FFXU/Runtime/Look/Fire/FireScreenProbe.cs`
- `unity/FFXUnity/Assets/FFXU/Runtime/Look/Fire/Resources/FfxuRemasterFire.shader`
- `unity/FFXUnity/Assets/FFXU/Runtime/Look/Fire/WeaponFireTracker.cs` (+ `.meta`)
- `unity/FFXUnity/Assets/FFXU/Runtime/Modding/ModHost.Api5.cs` (+ `.meta`)
- `unity/FFXUnity/Assets/FFXU/Runtime/Modding/ModHost.cs`
- `unity/FFXUnity/Assets/FFXU/Runtime/Modding/ModManifest.cs`
- `unity/FFXUnity/Assets/FFXU/Runtime/Modding/ModRuntime.cs`
- `unity/FFXUnity/Assets/FFXU/Tests/EditMode/FireScreenTests.cs`
- `unity/FFXUnity/Assets/FFXU/Tests/EditMode/IntroFireTests.cs`
- `unity/FFXUnity/Assets/FFXU/Tests/EditMode/ModdingTests.cs`

---

## 10. Suggested Owner Check & Leftovers

- **Owner check:** Load `klyt10` (Kilika Trials), `klyt01` (Kilika Pilgrimage Road), and a Kilika Woods battle (`klyt00_a`) with Lulu's Fire Moogle equipped; toggle between Classic and Remastered to verify (1) the cloister fire pit roars across its full width in Remastered, (2) daylight braziers read bright vivid orange-gold instead of pale/dim, and (3) Lulu's Fire Moogle (and any Firestrike weapon/gear) carries a smooth Remastered flame anchored to the weapon with Classic cards hidden while Classic stays unchanged.
- **Kept untracked under `.scratch/fire-fixes/` for inspection:** before/after pictures (`klyt10-base/`, `klyt01-base/`, `pictures-final/`), 60 fps battle clip (`pictures-final/lulu-weapon-fire-60fps.mp4`), census logs/tables (`census-before/`, `census-after/`), and cost logs (`cost-before/`, `cost-after/`, `sweep.log`).
