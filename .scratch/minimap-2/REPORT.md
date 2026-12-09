ready 4b6e5cd4

# B183 minimap-2 report

## Owner report 1: `2026-12-09_1937_lchb18` (Luca - Bridge, red destination arrow)

- **Cause:** FFXU's minimap/room map drew actors and script exits, but never read the game's active field destination markers from `AtelGetGuideMapActorInfo` (`0x0086b740`): ctrl work 0's script expansion-header `+0x18` table, per-worker override `+0xbc` (`Native_MinimapSetMarker` `0x0148` / `0x0147`, bit 31 set), visibility bit `+0x36` bit 11, and `flag::DESTINATION` (`0x2000`), drawn by `rcbgGuideUpdateEx` / `rcbgGuideDrawPlayer`.
- **Fix:**
  - Read active destination markers read-only from the arena via `ffxu_map_destinations` (`native/ffx-unity-core/src/abi/map.rs:343`, header `native/include/ffx_unity_map.h:35`, C# binding `unity/FFXUnity/Assets/FFXU/Interop/FfxGame.Map.cs:63`), matching `AtelGetGuideMapActorInfo` (including two-point line workers types 2/5 and map `0x99` marker 6 at story `0x618`).
  - Added `MarkerKind.Destination` (`MapMarkers.cs:12`, `MapMarkers.DestinationDirection` at `MapMarkers.cs:195`) and rendered the pulsing red dart on the minimap (un-faded rim pinning pointing outward toward the objective), enlarged room map, and Esc/bug-report stills (`MapView.cs:346`, `MapView.cs:653`, `MapView.cs:1008`).
- **Census (`ffx-import destinations`, full list in `.scratch/minimap-2/destinations-census.txt`):** 279 field rooms (329 events) checked; **94 rooms (103 events)** across 24 areas set `0x2000` (6 static in table `+0x18`, 90 dynamic `0x3201` via `0x0147`/`0x0148`, 7 blitzball pool events with variable marker). Key story points: Besaid `126/210/220`, Kilika `360/370`, Luca `492/500/512/514/617/630/730` (incl. `lchb18` map 77 at story `617`), Mushroom Rock `960/1020`, Thunder Plains `1335`, Macalania `1418/1455/1557/1565`, Bikanel `1965`, Calm Lands `2420`, Dome `2850`, pre-airship gate `2875`, Sin `3210`.
- **Pictures:** before: owner report `2026-12-09_1937_lchb18/screenshot.png` & `map.png`; after: `.scratch/minimap-2/after-lchb18-minimap.png`, `.scratch/minimap-2/after-lchb18-room.png` (`devsave=31`, `--map-jump=77,0`, Story 617).

## Owner report 2: `2026-12-09_2016_mihn00` (bug reports with enlarged map; red dots missing from legend)

- **Cause (bug reports):** (1) `BugReports.ReadKey` used `FfxuKeys.PressedFree(..., allowPcMenu: true)`, which rejected whenever `host.Captured` was true — blocking `Insert` over the enlarged room map (`MapView`), room graph, launcher, operations menu, saves screen, F12 panel, and debug editors. (2) `BugReports.Show` never called `UiOrder.Forward(_layer)`, leaving the pre-warmed `pc-report-layer` behind overlays opened later (such as `room-graph-layer`). (3) Capturing overlays besides `PauseView` did not check `BugReports.Active`, letting `Esc`/navigation leak while the box was open.
- **Fix (bug reports):**
  - Added `FfxuKeys.BugReportKeyReady` / `BugReportKeyAllowed` (`FfxuKeys.cs:689`, wired at `BugReports.cs:358`) so `Insert` fires whenever focused, not binding a key in Controls, and not typing in a visible text field.
  - Added `UiOrder.Forward(_layer!)` in `BugReports.Show` (`BugReports.cs:831`) and `FfxuKeys.BlockHeld()` on close (`BugReports.cs:937`).
  - Guarded all capturing overlays against `BugReports.Active`: `MapView.cs:764`, `RoomGraphView.cs:728`, `DebugLauncher.cs:91`, `OperationsMenu.cs:99`, `TestHelper.cs:195`, `AtelView.cs:575`, `GameEditorWindow.cs:223`, `StateOverlay.cs:60`, `Ui.cs:637`. Added `--selftest-bug-report-overlays` (`Runtime/SelfTests/BugReportOverlaysTest.cs`).
- **Cause & fix (legend):** Red/coral dots (`Color32(255, 150, 120)`) are `MarkerKind.Creature` (field monsters/chocobos kind 1, e.g. `m250` on Mi'ihen, and aeons kind 3). `MapView.LegendKinds` omitted `Creature`, `OpenedChest`, `Destination`, and `Ping`. Updated `LegendKinds`/`LegendNames`/`LegendAlways` (`MapView.cs:44`, `SyncLegendItems` at `MapView.cs:1029`, `ffxu-map.uss:44`) so every drawn `MarkerKind` appears in the legend (`You`, `Party`, `People`, `Creatures`, `Objective`, `Save sphere`, `Treasure`, `Opened`, `Exit`, plus `Ping` whenever drawn).
- **Pictures:** before: owner report `2026-12-09_2016_mihn00/map.png`; after: `.scratch/minimap-2/after-mihn00-minimap.png`, `.scratch/minimap-2/after-mihn00-room.png` (`devsave=32`, Story 734).

## Checks & cost

- `tools/native.sh clippy`: 0 warnings; `tools/native.sh test`: 412+ unit/integration tests pass (0 failed, 0 skipped; 4 map ABI tests incl. new destination tests); `tools/native.sh build linux && install-unity linux`: ok (`nm -D` confirmed `ffxu_map_destinations`).
- `tools/unity.sh check`: `FFXU compile ok`; `tools/unity.sh test EditMode "Map|Minimap|BugReport|PauseInfo"`: 175 passed, 0 failed (3 pre-existing rig-map skips; all 6 new map/legend/bug-report tests passed).
- `--selftest-bug-report-overlays --devsave=7`: PASS on `x-boss` (filed 5 reports via real `Insert`/`Ctrl+Enter` over minimap, enlarged map with `Esc` cancel check, room graph z-order check, Esc menu, and game field menu; 0 exceptions).
- `--selftest-hotkey-capture --devsave=7`: PASS on `x-boss` (0 exceptions).
- `tools/xleft.sh sweep 7 15 27`: 3/3 PASS, exact map/update matches, median/worst mean RGB diff `6.897 / 9.286` (all within `12/255`).
- **Cost (`--map-bench` on `x-left`, `--exclusive`, `lchb18` Remastered, 1861×1024 Vulkan, RX 5700 XT; `GPU during the run: others 0.5% on average, 1.1% at most, over 26 samples; GPU busy 56% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 24% on average, 32% at most`):**
  - No map baseline: main work `2.486` / p95 `3.959` ms; render `1.020` / p95 `1.367` ms; GPU `2.480` / p95 `3.646` ms.
  - Minimap standing (active pulsing red arrow): main work `2.572` / p95 `4.159` ms (map own `0.208` ms, `64 B/frame` = `+0 B` over baseline); render `0.991` / p95 `1.293` ms; GPU `2.513` / p95 `3.675` ms (`+0.059` ms vs mean baseline).
  - Room map enlarged (9-item legend + red arrow): main work `2.253` / p95 `2.695` ms (held baseline `2.217` / p95 `2.695` ms); render `1.116` / p95 `1.402` ms (baseline `1.053` / `1.347` ms); GPU `2.595` / p95 `3.902` ms (baseline `2.442` / `3.613` ms; `+0.152` ms).
- **Lua API:** Stayed in C#/HLSL/native because minimap rendering, SDF marker quads, arena reads, and UI input capture live in core engine systems; no new Lua API was needed.
- **Left in `.scratch/minimap-2/`:** `PROMPT.md`, `REPORT.md`, `destinations-census.txt`, and the 4 cited after-pictures (`after-lchb18-minimap.png`, `after-lchb18-room.png`, `after-mihn00-minimap.png`, `after-mihn00-room.png`). Run folders on `x-left` and `x-boss` cleaned (`clean --all`).

## Owner check

In the next build:
1. Visit **Luca - Bridge** (or Mi'ihen Highroad) while a story objective is active: verify the pulsing red arrow appears on the minimap rim and on the enlarged room map (`M`), pointing the same way as the original game.
2. Enlarge the map (`M`), press **Insert**, type a note, and file with **Ctrl+Enter** (and try **Esc** to cancel without closing the map); also try **Insert** over the Room Graph (`~` › Room graph) and Esc menu.
3. Open the enlarged room map (`M`) on **Mi'ihen Highroad**: check that the red/coral creature dots, red objective arrow, and opened chests all appear in the bottom legend bar.
