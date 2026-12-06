review minimap-kilika: land with follow-ups
275a9fdf (reviewed lane head 1fca4ba2; ffxu-dev merged at 91bd8446 and 4e662f5d through 51725ba5)

Independent review of lane B96 `minimap-kilika`. The root cause diagnosis (`FloraMoss` swapping opaque `FFXU/Classic/Map` materials to `FFXU/Flora/MossMap`, which `MapSurfaces.Of` dropped) is confirmed across Kilika and Besaid. Four real bugs were found during review and fixed on `lane/minimap-kilika`, one commit each, with EditMode tests and live verification at `275a9fdf`.

## Findings and fixes (committed on `lane/minimap-kilika`)

1. **`20f9f14c` (P1) — Unmarked sky domes widened `RoomShell`; far-class water planes dropped.**
   - `MapView.cs:384-445`, `MapRenderer.cs:103-110,275-320`: `MapSurfaces.IsSky(DobjKind)` only checked `m_DObjKind == 1`. Unmarked UV-scrolled sky/cloud domes detected by `StateView3D.SkyRenderers` (e.g. `bsil05`) were still added to the minimap and expanded `RoomShell`, while `m_DObjKind == 1` `FFXU/Classic/Water` sea planes (e.g. `slik02`, `bsil07`) were dropped outright.
   - **Fix:** Skip renderers in `StateView3D.SkyRenderers` on load (`MapView.IsSkyRenderer`, zero-alloc); pass `DobjKind` into `MapRenderer.SetRoom` so `farClass` drops all non-water parts while keeping `FFXU/Classic/Water` (`MapSurfaces.IsWater`) drawable without widening `RoomShell` or `RoomBounds()`. Updated `Runtime/Map/README.md` and added `FarClassWaterPlanesDrawWithoutWideningRoomShell` in `RoomMapTests.cs`.

2. **`30a76872` (P1) — Long room titles overflowed at 4:3 instead of shrinking beside the room-number pill.**
   - `ffxu-map.uss:19-28`, `MapView.cs:919-923,1021-1028`: `.map-title-row` and `.map-title` lacked `min-width: 0`, so Unity UI Toolkit (Yoga) kept flex items at their intrinsic text width and pushed `.map-room-id` toward `GAME HELD` on narrow aspects or long place names. Clearance margin was also tight (`roomWidth - 160f`, while `GAME HELD` sits 136 UI units from the right chrome edge).
   - **Fix:** Added `min-width: 0; max-width: 100%` on `.map-title-row` and `min-width: 0` on `.map-title`; extracted `MapView.HeadMaxWidth(float roomWidth) => Mathf.Max(120f, roomWidth - 172f)`. Added `RoomTitleClearsBadgeAndShrinksAtNarrowAspects` in `RoomMapTests.cs` and verified visually at `1024×768` (4:3) with a 60-character place name (`Bikanel Island - Sanubia Desert - Central Ruins (North ...` cleanly ellipsized beside `Map 70 · bsil00`, clear gap to `GAME HELD`).

3. **`b07069ec` (P2) — Same-frame blur stacking window on menu open; warm-up dimmed to transparent.**
   - `PcMenuBackdrop.cs:32-38,416-420`, `MapBackdrop.cs:20-41,84-105,171-175`: `MapBackdrop` only checked `PcMenuBackdrop.AnyActive` inside `Sync()` / `BeforeRender`, leaving a window when Esc/Field/Results menus called `PcMenuBackdrop.Start()` synchronously before `MapView` ticked. Also, `AnyActive` included `AnyWarming`, which cleared the dim alpha to 0 instead of keeping plain dim during boot warm-up.
   - **Fix:** Added `PcMenuBackdrop.Started` event fired in `Start()`; `MapBackdrop` subscribes a cached `Off` delegate in its constructor and unsubscribes in `Dispose()`, synchronously releasing its `LookPasses` entry on menu start. Separated `PcMenuBackdrop.AnyWarming` so warm-up falls back to plain dim without adding a blur pass. Extended `RoomMapBackdropMatchesEscMenuModesAndFadesWithOpening` in `RoomMapTests.cs`.

4. **`275a9fdf` (P1) — `ffxu.state.room.name` could lag by up to 0.25 s on room change or title return.**
   - `ModRuntime.cs:208-225`, `ModHost.cs:701-705`: `ModRuntime.Read()` throttled `SavePlace` lookup to every 0.25 s (`_nextPlace`), so on a room change or return to the title screen `ffxu.state.room.name` (and `map_name` / `map_loaded`) could still hold the previous room's place name during the transition frame.
   - **Fix:** Reset `_nextPlace = 0` whenever `w.Map != _state.Map` or `!string.Equals(_state.Level, level, StringComparison.Ordinal)` so `MapName` refreshes immediately on room change and title return. Matched ordinal string comparison for `MapName` in `ModHost.PushState`. Expanded `RoomStateExposesIdLevelKeyAndNameReadOnly` and added `RoomStateAllocatesNothingPerFrameWhenNoModReadsIt` (`Allocations.Least == 0`) in `ModdingTests.cs`.

## Map shader audit (Classic and Remastered)

| Material / pass | Look(s) | Minimap action | Why |
|---|---|---|---|
| `FFXU/Classic/Map` opaque (`_DstBlend == Zero`) | Classic, Remastered | **Drawn** (Solid, pass 0) | Core room geometry (floors, walls, docks, huts, cliffs, bridges, stairs). |
| `FFXU/Classic/Map` alpha-cut (`_DstBlend == Zero`, `FFX_ALPHA_TEST`) | Classic, Remastered | **Drawn** (Solid, pass 0, `_Cut = _AlphaThreshold`) | Leaf cards, fences, grates; clipped at material's threshold. |
| `FFXU/Classic/Map` blended + ZWrite (`_SrcBlend ∈ {SrcAlpha, One}`, `_DstBlend == OneMinusSrcAlpha`, `_BlendOp == Add`, `_ZWrite > 0.5`) | Classic, Remastered | **Drawn** (Layer, pass 1, render-queue order) | Blended water ripples, decals, semi-opaque overlays; flat dark shadows / alpha-shaped light blobs skipped via `MapSurfaces.Film`. |
| `FFXU/Classic/Map` blended no-ZWrite (`_ZWrite <= 0.5`) or additive / subtractive / multiply | Classic, Remastered | **Skipped** | Light shafts, glows, shadows, atmospheric films that would wash out the map. |
| `FFXU/Flora/MossMap` | Remastered | **Drawn** (Solid, pass 0) | Swapped by `FloraMoss` from opaque non-cut `Classic/Map` (height ≤ 700, emissive ≤ 0.25); copies blend/ZWrite/alpha/cull properties. Skipping it caused B96. |
| `FFXU/Foliage/Map` | Remastered | **Drawn** (Solid or Layer, same blend/ZWrite/cut rules) | Swapped by `FoliageRuntime` for plant meshes; matches Classic draw classification. |
| `FFXU/Classic/Water` | Classic, Remastered | **Drawn** (Solid, pass 0, `_Flat = 1`) | Flat water tone; `m_DObjKind == 1` sea planes (`slik02`, `bsil07`) draw without widening `RoomShell`. |
| `FFXU/Classic/Layer` (`map2d` / `prerendered`) | Both | **Skipped** | 2D background layers, not 3D room geometry. |
| `FFXU/Classic/Character` (`chrlit`) | Both | **Skipped** | Characters draw as map markers, not room meshes. |
| `FFXU/Look/FallingWater` & other Remastered passes (`RemasterFire`, `FoliageGrass`, `FloraCover`, `FloraBush`, `FloraUnderwater`, `FloraDetail`, `GroundShadow`, `CausticsField`, `Underwater`) | Remastered | **Skipped / not on `world.MapParts`** | Rendered via separate URP passes onto `ClassicCamera`, never placed in `world.MapParts`, so nothing is drawn twice. |
| Sky domes & far scenery (`m_DObjKind == 1` non-water; unmarked domes in `StateView3D.SkyRenderers`) | Both | **Excluded on load** | Neither drawn nor included in `RoomShell` / `RoomBounds()`. |

**Rooms verified visually:**
- Before/after captures (Remastered & Classic, 12/12 `PASS`, Remastered parts == Classic parts): `ptkl01` (43), `ptkl10` (53), `klyt00` (18, stairs to Pilgrimage Road restored), `klyt01` (65), `bsil00` (70), `bsvr00` (17, temple steps/huts restored).
- Additional live runs on `275a9fdf`:
  - Indoor room: `bsvr02` (Map 60, `Besaid - Crusaders Lodge`, `--devsave=8`) — 7 room parts, 11 blended layers, 485 floor tris, blur active, clean framing (`PASS`).
  - `bsil01` (Map 19, `Besaid - Beach`, `--devsave=11`) — 60 room parts, 26 blended layers, 2 sky meshes excluded, S.S. Liki & dock drawn cleanly (`PASS`).
  - 4:3 long title (`1024×768` headless on `bsil00`, `--map-name="Bikanel Island - Sanubia Desert - Central Ruins (North West)"`) — title cleanly ellipsizes beside `Map 70 · bsil00` with clear gap to `GAME HELD` (`PASS`).

## Verification summary (items 2–4)

- **Room number & settings:** `MapSettings.DefaultShowRoomNumber` defaults to `BuildFlavor.IsDev` (on in dev builds, off in release). `OptionsPanel` Interface row `"Show room number"` persists via `UserSettings` (`minimap.roomNumber`), overrides cleanly with `--minimap-room-number=on|off`, and is tested in `PcSettingsTests`, `PcMenuTests`, and `RoomMapTests`.
- **Blur:** `MapBackdrop` matches `PcMenuBackdrop` across Glass (`CausticGlass`), Blur (`MaskedBlurPass`), and Dim modes in both Classic and Remastered; driven by `shown * Eased`; off when closed or minimap-only; released immediately on map close, room change (`LoadRoom`/`ClearRoom`), title return (`Hide()`), `Dispose()`, and synchronously via `PcMenuBackdrop.Started` when Esc/Field/Results menus open.
- **Lua `ffxu.state.room`:** Read-only proxy (`id`, `level`, `key`, `name`; rejects field writes, table replacement `ffxu.state.room = {}`, and `table.insert`), refreshes immediately on room change and title return, documented in `docs/modding.md`, and verified at `0 B` managed allocation per frame when no mod reads it (`ModdingTests.RoomStateAllocatesNothingPerFrameWhenNoModReadsIt`).

## Cost (`x-left` `--exclusive`, `bsil00`, at `275a9fdf`)

Hardware: `AMD Radeon RX 5700 XT (RADV NAVI10)`, Vulkan, `1861×1024`, `bsil00` (72 parts, 24 blended layers, 839 floor tris, blur on).

`GPU during the run: others 0.5% on average, 0.9% at most (18:03:42 gnome-shell:0.9), over 32 samples; GPU busy 58% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 33% on average, 52% at most`

| Phase (held world) | Main work ms (mean / p95 / p99) | Render ms (mean / p95 / p99) | GPU ms (mean / p95 / p99) | Frame gap ms (mean / p95 / p99) | Map alloc |
|---|---:|---:|---:|---:|---:|
| Closed (`held, no map`) | `1.745 / 2.078 / 2.284` | `0.825 / 1.135 / 1.190` | `2.130 / 2.896 / 3.483` | `3.039 / 3.460 / 3.678` | `0.0 B/f` |
| Open (`room map`, blur on) | `1.893 / 2.341 / 2.593` (+0.148) | `0.939 / 1.247 / 1.303` (+0.114) | `2.433 / 3.163 / 3.836` (**+0.303**) | `3.451 / 3.940 / 4.440` | `0.0 B/f` |
| Dragging (`room map`, redraw every frame, blur on) | `2.400 / 2.848 / 3.268` (+0.655) | `0.911 / 1.236 / 1.299` (+0.086) | `2.796 / 3.889 / 4.487` (**+0.666**) | `3.962 / 4.471 / 4.940` | `0.0 B/f` |

Running-world minimap deltas (vs `running, no map` avg GPU `2.481 ms`): standing `+0.111 ms` GPU, walking `+0.225 ms` GPU, full-redraw `+0.494 ms` GPU, `0.0 B/f` across all phases.

## Checks (all at `275a9fdf`)

- `tools/native.sh build linux && tools/native.sh install-unity linux`: exit 0.
- `tools/unity.sh check`: `FFXU compile ok` (exit 0).
- `tools/unity.sh test EditMode "RoomMapTests|ModdingTests|PcSettingsTests|PcMenuTests|FieldMenuBackdropTests"`: **204 passed, 0 failed, 0 skipped** (1.06 s).
- `tools/unity.sh test` (full EditMode suite): **1,497 passed, 0 failed, 7 skipped** (1,504 total, 8.55 s).
- `tools/unity.sh build linux64`: `FFXU build linux64: Succeeded (0 errors)`.
- `python3 -I tools/check-privacy.py`: `privacy: clean`.

## Follow-ups (non-blocking)

1. **Live look / foliage quality toggle in the same room (`MapRenderer._textured`):** If a room loads under Remastered (after `FloraMoss`/`FoliageRuntime` swaps materials) and the player later presses `F7` to Classic or changes Foliage Quality without changing rooms, `MapRenderer._textured` still references the swapped `MossMap`/`FoliageMap` material instances rather than the original `Classic/Map` materials, so animated textures on moss/foliage-swapped opaque surfaces stop refreshing on the minimap until the next room load (no crash/blanking; Besaid's blended ripples remain `Classic/Map` and keep animating).
2. **Future swapped map shaders:** Any future Remastered pass that swaps `FFXU/Classic/Map` to a new shader name must also register that shader in `MapSurfaces.Of`.
3. **Title screen room state:** While on the title screen, `ffxu.state.room` reports `id = 23` (`0x17`), `level = "/map/titl/titl02/"`, `key = "titl02"`, `name = ""` (matching `ffxu.state.map` / `map_name`); before game start or when cleared, `id = -1`, `level = ""`, `key = ""`, `name = ""`.
4. **`ffxu-dev` doc tip:** `ffxu-dev` gained one doc-only commit (`5d93c209`, `docs/lanes/OWNER-CHECKS.md`) after the code/test runs; clean merge at land time.
