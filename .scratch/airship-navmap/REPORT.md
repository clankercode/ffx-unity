ready 89057625f

# B380 `airship-navmap` — Airship NavMap widescreen, terrain orbit speed, and post-voice wait

All three owner reports occur in `hiku21` (map 382, Airship · Bridge NavMap, event `hi/hiku2100.ebp`). Developer save `--devsave=108` reaches map 382 via Save Sphere → Board airship → talk to Cid.

## 1. Causes & evidence

1. **Widescreen layout & clouds over UI (`2026-12-15_0017_hiku21`, 2810×1347, 2×):** Two distinct causes:
   - *Draw order:* `ClassicMaterials.LayerPass` rendered UI prerender overlays on `UniversalForward` (during `RenderTransparents`, queue `3900+i`) *before* `EffectRenderPasses._main` (`AfterRenderingTransparents`) and `_dtt` (`+2`), whereas `FFX.exe` (`PhyreScene_DrawUIPrerenderScene` in `late()`) draws UI overlays *after* 3D main/DTT VFX and before screen fades. 3D cloud VFX (`hiku21/fp/`) therefore drew on top of the buttons, radar, destination list, and bottom ticker bar.
   - *Ultrawide centering:* `hiku22` has 48 layers: full-height left sidebar `L01` (`px=[0, 126.6]`, `py=[-5.8, 448.0]`), left buttons/HELP bar/radar/list rows (`pxMin < 150`), and bottom bar `L02/L08/L09` + popups `L28/L29` (`pxMin >= 150`, centered at `px≈318`). Centering the 16:9 canvas at `aspect > 16:9` (`scaleX < 1`) detached the left sidebar from the left edge, leaving an empty blue ocean strip on the left.
2. **Terrain spin scales with game speed (`2026-12-15_0147_hiku21`, 2810×1347, 3×):** Opening the Select Destination list (`worker 9 e6 l57`) runs `req0(1, 0, 8)` → `worker 0 e8`, which eases for 30 frames onto `polar(270, -58, 76)` and enters loop `l1` (`hiku2100` lines 91–103): `Native_Cam_6011(360)` (`MsCameraMoveFrame(cam, 1, 1, 360, 1)`) → `Native_Cam_6005(-180.0, 0, 0)` (`-0.5°/tick = -15.0°/s` at 1×) → `Native_CamWait()`. Because `MsCameraProcess` (`0x007b_e110`) advances each lane frame (`mv + 0xe`) by `+1` per game update, ×3 ran 90 updates/s = `44.96°/real-s`.
3. **Silent wait after Cid's confirmation line (`2026-12-14_1743_hiku21`, 3440×1440, 3×):** After confirming Yes (`L29` hidden), `hiku2100` (lines 6380–6405) keeps Window 1 (Help bar: `TO_WINDOWS +4` kind=1, `TO_MSG_WINDOWS +0x18` anchor=0, `atel_type=0x3002`) open while playing Cid's uncaptioned voice `820159684` ("Yee haw, here we go!") via `Native_VoiceStart_End`, polls `Native_VoiceIsPlaying` / `Native_SoundWait_Poll` (`SndGetStreamState()`), and immediately hides layers and calls `Native_MapChange` (zero dead wait in script). `msg_skip::on_snd_get_stream_state` blindly set `voice_heard = true` on Window 1 and `is_dialogue_window` admitted corner-anchored borderless HUD labels, so once Cid's stretched ×3 clip ended (~0.6–0.9 s), `hold_voice_end` returned `SndGetStreamState() = 1` for up to `VOICE_HOLD_CAP_MS` (4.0 s from `opened_ms`), freezing the map load in silence for ~2.5–3.5 s.

## 2. Fixes & commits

- **`dfbf30b96` — Ultrawide UI overlay docking & post-VFX overlay pass** (`ClassicLayer.shader`, `ClassicSurface.hlsl`, `ClassicMaterials.cs`, `ClassicPost.cs`, `MapLayers.cs`, `MessageView.cs`, `MapLayersTests.cs`):
  - Added `"FfxuUiOverlay"` pass in `ClassicLayer.shader` and `ClassicPost.UiOverlayPass` at `AfterRenderingTransparents + 3` (after `EffectRenderPasses._main`/`_dtt`, before `DecodePass`/`ScreenPass`), enqueued only when `MapLayers.UiOverlayActive` is true. `LayerPass(..., uiOverlay: true)` routes UI overlays exclusively to `FfxuUiOverlay`.
  - Structurally detects left-sidebar overlays (`IsLeftSidebarLayer`: `pxMin <= 2 && pxMax < 256 && height >= 400`) and shifts left-group layers (`pxMin < 150`) by `_LayerOffsetX = scaleX - 1` at `scaleX < 1` (docking `L01` to `NDC x = -1.000` with zero stretching while keeping `L02/L08/L09/L28/L29` within `0.004` NDC of open-viewport center). `MessageView.AnchorBorderless` shifts borderless help text in lockstep (`paint.x = 0`) when `MapLayers.UiOverlayLeftDocked` is true. Single-layer full-screen overlays (`IsFullScreenOverlayLayer`) expand to `effectiveScaleX = 1` above 16:9. 4:3 and 16:9 are unchanged.
- **`778ced4a9` — Ambient polar camera orbits at 1× speed** (`native/ffx-unity-core/src/orbit_camera.rs`, `lib.rs`, `game.rs`):
  - Bytecode-detects continuous `{0x6011, 0x6005, 0x601a}` orbit loops (`orbit_loops(script)`, cached per script block) when `MsCameraMoveFrame` is called with `(side=1, mode=1, kind=1)` (unique to `Native_Cam_6011`, since `ffx-script` dispatches `0x6011` directly in Rust and calls `MsCameraMoveFrame` through the hook table).
  - Above ×1, scales tracked lane `(total, frame)` by `speed` around `MsCameraProcess` (`0x007b_e110`) and advances logical 1× progress by `1 / speed` per update, giving exact 1× angular velocity (`15.0°/real-s`) and instant live speed-toggle response; zero guest-memory writes at ×1.
- **`89057625f` — Skip borderless HUD labels & stale windows in voice-end hold** (`native/ffx-unity-core/src/msg_skip.rs`, `AirshipLanguageSelfTest.cs`, `docs/dev-tools.md`):
  - Added `Eligibility.borderless_label` (`(win_kind == 1 || win_kind == 2) && msg_anchor != 4`, matching `MessageView.IsBorderlessLabel`) and excluded it in `is_dialogue_window`.
  - Added `MAX_PRE_VOICE_TICKS = 30` in `on_snd_get_stream_state`: windows already open >30 ticks without voice cannot claim a later uncaptioned voice clip. Centred style-1 voiced subtitles (`anchor == 4`) and real voiced dialogue are unaffected.
  - Added `--airship-navmap-probe` / `--airship-travel-speed=1|3` / `--airship-skip-orbit` to `AirshipLanguageSelfTest` and updated `docs/dev-tools.md`.

## 3. Censuses (class-wide scope)

- **2D overlay rooms (27 rooms in `docs/rooms-3d-census.md`, inspected via `ffx-import map2d`):**
  - 1 left-sidebar interactive HUD overlay (`hiku21` / localized `hiku21..hiku30`) → post-VFX pass + left-docked at `aspect > 16:9`.
  - 14 centered Spira route-map overlays (`bika01, genk10, genk16, kami00, kino00, kino04, luca06, mcfr00, mcfr14, mtgz00, ptkl00, slik00, swin00, swin02`) → post-VFX pass, stay centered 16:9.
  - 6 single-layer uniform full-screen overlays (`bjyt05, bsil00, znkd03, znkd04, znkd05, znkd07`, `512×512`) → post-VFX pass + expand to full width at `aspect > 16:9`.
  - 6 non-UI-overlay 2D rooms (`bltz02, dome02, mmmc00, titl00, titl01, titl02`) → untouched.
- **Ambient polar orbit loops (full VBF scan via `orbit_camera::tests::census_only_ambient_polar_orbit_events_match_orbit_loops`):**
  - 9 map-table events (`bltz0000`, `bltz0001`, `bltz0002`, `bltz0004`, `bltz0005`, `bltz0006`, `hiku0800`, `hiku2100`, `lchb0806`), plus 11 VBF regional/Vita/test copies (`cn_bltz0000/0005/0006`, `psv_bltz0000/0005/0006`, `psv_hiku2100`, `psvcn_bltz0000/0005/0006`, `test39`); **0 of 361** monster scripts.
- **Voiced `VoiceStart_End` calls (329 map-table events, 8,168 calls):**
  - 7,516 with an open window (`0x2002`: 7,197; `0x6002`: 140; `0x3002`: 163; `0x7002`: 11; `0x0000`: 5) and 652 without an open window (126 events). Only 3 calls occur with an open `kind 1/2 && anchor != 4` window (`hiku2100` w1, `znkd1000` w1/w3); **0 of 7,513** real voiced dialogue/subtitle lines use `kind 1/2 && anchor != 4`.

## 4. Tests that failed first (Red → Green)

- **Rule 1 (`MapLayersTests`):** Mutating `LayerPass` (keeping `UniversalForward` on), `UiOverlayLayerOffsetX` (`0`), `UiOverlayEffectiveScaleX` (`scaleX`), and `AnchorBorderless` (ignoring `leftDocked`) failed **4/4** new tests (`LayerPassRoutesUiPrerenderOverlaysToDedicatedPostVfxPass`, `LeftDockedUiOverlayShiftsLeftHudFlushAndKeepsCenterControlsCenteredAtUltrawide`, `FullScreenSingleLayerUiOverlayFillsUltrawideViewportWithoutSideBars`, `AnchorBorderlessShiftsHelpTextWithLeftDockedUiOverlay`, exit 8) → restored: **92/92** EditMode passed.
- **Rule 2 (`orbit_camera::tests::`):** Disabling `speed > 1.01` scaling failed `orbit_progress_matches_x1_angular_rate_across_speeds_and_live_toggles` (exit 101, panic at `orbit_camera.rs:472:60`) → restored: **3/3** passed (including full VBF census).
- **Rule 3 (`msg_skip::tests::`):** Running new tests before the fix failed both `voice_hold_does_not_hold_borderless_hud_label` (`left: 1, right: 0`) and `voice_hold_ignores_stale_window_open_long_before_voice_starts` (`left: 1, right: 0`), while `voice_hold_keeps_centered_style1_voiced_subtitle` passed → after fix: **26/26** passed.

## 5. Live timings & pictures (all 8 inspected directly)

- **Terrain orbit speed on Select Destination page (`devsave=108`, map 382):**
  - ×1: **`15.00 deg/s`** (`-45.0°` in `3.000 s`, 90 updates)
  - ×3 before fix: `44.96 deg/s` (`-135.0°` in `3.003 s`, 270 updates)
  - ×3 after fix: **`14.97 deg/s`** (`-45.0°` in `3.007 s`, 270 updates, **`ratio = 1.00`**)
- **Cid confirmation (`L29` hidden) → new map loaded (`destMap=19`, Besaid Island; `--msg-trace`):**
  - ×1: **`2.769 s`** (Cid's 1× clip + 15-frame fade, zero dead wait; `.scratch/airship-navmap/probe-x1.log`)
  - ×3: **`0.932 s`** (`2.769 / 3 = 0.923 s`, zero dead wait, zero `VOICE_HOLD` on `hiku21` w1, while bridge voiced dialogue `w=0` still logs `VOICE_HOLD x1_ms=2133`; `.scratch/airship-navmap/probe-x3.log`)
- **Pictures (`.scratch/airship-navmap/pics/`, all visually verified):**
  - `rem-16x9-main.png` / `cls-16x9-main.png`: Original 16:9 NavMap framing (sidebar, List/Input/Search, radar, HELP bar, bottom bar), crisp text, zero clouds drawing over any UI element.
  - `rem-16x9-list.png` / `cls-16x9-list.png`: Original 16:9 destination list (`Sin`..`Guadosalam`), zero clouds over list rows or bottom bar.
  - `rem-21x9-main.png` / `cls-21x9-main.png`: 21:9 (1680×720) — left sidebar, buttons, circular unstretched radar, HELP bar, and `"List: Select airship destination list."` docked flush to left edge with zero gap; bottom bar centered in open viewport right of sidebar; zero clouds over UI.
  - `rem-21x9-list.png` / `cls-21x9-list.png`: 21:9 (1680×720) — entire destination list panel, rows, down arrow, and `"Select destination."` docked flush left with zero gap or stretching; bottom bar centered right of sidebar; zero clouds over UI.

## 6. Cost & Lua rationale

- **Cost:** Zero per-frame overhead outside active UI prerender overlays (`ClassicPost.UiOverlayPass` is not enqueued when `MapLayers.UiOverlayActive` is false) and zero guest-memory writes at ×1 (`orbit_camera::on_ms_camera_process` short-circuits when `orbits.is_empty()` or `speed <= 1.01`; `orbit_loops` is cached once per script block and only queried when `MsCameraMoveFrame` receives `(side=1, mode=1, kind=1)`).
- **Why C#/HLSL/Rust instead of Lua:** Render-pass ordering (`ClassicPost.UiOverlayPass`, shader `_LayerOffsetX`) requires URP `ScriptableRenderPass` and `ClassicLayer.shader`, and camera/voice timing hooks (`MsCameraProcess`, `SndGetStreamState`) live in the native `ffx-unity-core` hook table.

## 7. Checks run

- `tools/unity.sh check` → `FFXU compile ok` (0 errors)
- `tools/unity.sh test EditMode "MapLayers|RoomAspect|MessageView|MessagePages|LocalizedAssets"` → **92/92 passed** (6.30 s)
- `tools/native.sh clippy` → 0 warnings, exit 0
- `tools/native.sh test orbit_camera::tests::` → **3/3 passed** (0 game-gated skipped)
- `tools/native.sh test msg_skip::tests::` → **26/26 passed** (0 game-gated skipped)
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/airship-navmap tools/xleft.sh --host x-left sweep 7 15 27` → **3/3 exact PASS** (save 7: `9.145`, save 15: `6.893`, save 27: `6.681`, median/worst `6.893 / 9.145`, all exact checkpoints)
- `python3 -I tools/check-privacy.py` → `privacy: clean`
- Box cleanup: `tools/xleft.sh --host x-left clean --all` (removed 295M) and `tools/xleft.sh --host x-boss clean --all` (removed 385M).

## 8. Left in `.scratch/airship-navmap/`

- `PROMPT.md` (lane brief pointer), `REPORT.md` (this report), `pics/{rem,cls}-{16x9,21x9}-{main,list}.png` (8 cited NavMap pictures), `probe-x1.log` / `probe-x3.log` (cited live timing logs), `sweep-report.md` (cited final sweep table). All temporary disassemblies, build logs, XMLs, and remote player copies were removed.
