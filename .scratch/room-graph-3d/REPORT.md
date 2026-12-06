ready 82de3711

# Lane B137 `room-graph-3d`

## 3D view, controls & 2D switch
- **3D view (default)** (`RoomGraphLayout3D.cs`, `RoomGraphScene3D.cs`, `RoomGraphView.cs`): renders on layer `29` via its own URP Base camera (`depth = 50`, no shadows/post-processing, masked off `ClassicCamera`), keeping the game running underneath with zero per-frame work when closed. Procedural Spira ocean, mainland bridges, and elevated region plateaus (`Y = 0` ocean to Gagazet `4.25`, floating Airship `6.40`/Sin `5.35`; nothing of the game in repo) hold 329 3D room crystals seeded from `RoomGraphLayout` + 3D force/separation pass, 3D Bezier exit links (one-way 3D cones), and pooled UI Toolkit labels (room names appear on zoom).
- **Controls**: smooth zoom `Spira` → `Region` → `Room` (opens on current room). Mouse: left-drag orbit, right/middle/Shift-drag pan, wheel zoom; keys: arrows/`WASD` select, `Q`/`E` orbit, `PgUp`/`PgDn` zoom, `F` fit, `C` current, `/` search, `Enter` card, `Tab` 3D↔2D; pad: L-stick/D-pad select, R-stick orbit, `LT`/`RT` zoom, `LB` 3D↔2D, `A` card, `B` back, `X` fit, `RB` current, `Y` search. Search, details card, entrance picker, and **Warp here** work in both views; switching 3D↔2D keeps the shared model, live state, selection, and open card.
- **Why C# + Rust (not Lua)**: needs a dedicated URP `Camera`, procedural 3D `Mesh` builders, `Painter2D`, and native Atel/save interop.

## Locked, unlocked & visited states
- **Visited** (`map_jump.rs`, `ffxu_room_graph_save_state`): `g_SaveData` (`0x0112ca90`) has no full per-room visited bitset (`g_SaveWalkMap` `+0x350c` indexes 4 model map IDs, not event rooms). We read `current` (`+0x00`), `last` (`+0x02`), `saved` (`+0xba`/`+0xc2`), `last_save_sphere_map` (`+0xc54`), `affection_room_flags` (`+0x4c`, 20×`u32`), `unlocked_airship_destinations` (`+0xc81`, 12 bits), `story_progress` (`+0xbec`), and `play_time` (`+0xbc`), plus session visits (cleared on save reload); unflagged rooms show `"Not recorded in save"`.
- **Exits** (`native/ffx-import/src/exits.rs`): CFG analysis of Atel `story_progress` (Storage 0 `+0x0a00`) guards around `MAP_CHANGES`, conservatively gating `req*`-called and branched-`init` entries (`open ⊆ possible`, never guessed). Live archive census (329 rooms, 677 exits): **424 `always`**, **39 `story`**, **18 `story_partial`**, **196 `unknown`**.
- **Refusals** (`ffxu_map_jump_refused_rooms`): exports all 66 statically refused rooms from `check_target` (`0..402`, 0 in catalogue), marked crimson with reasons on the card.

## Cost (1920×1080 on `x-left`, `--exclusive`, `82de3711`)
Cold open (uncached archive + CFG scan): **981.4 ms** (load 898.7 ms off-thread); warm open: **2.96 ms**. Game stays **142–246 fps** underneath across all views.
`GPU during the run: others 0.1% on average, 0.5% at most (10:34:06 gnome-shell:0.5), over 12 samples; GPU busy 51% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 25% on average, 32% at most`

| Phase (3 s, 3D orbiting) | Main work mean / p95 / p99 (ms) | Render mean / p95 / p99 (ms) | GPU mean / p95 / p99 (ms) | Frame gap mean (fps) |
|---|---:|---:|---:|---:|
| `closed_baseline` | 3.72 / 5.33 / 5.67 | 1.17 / 1.48 / 1.65 | 2.91 / 4.24 / 5.09 | 4.10 ms (244.1) |
| `open_3d_spira` | 5.46 / 7.00 / 7.43 | 1.45 / 1.79 / 2.02 | 3.95 / 6.04 / 6.61 | 5.47 ms (182.8) |
| `open_3d_region` | 7.02 / 9.03 / 9.57 | 1.51 / 1.91 / 2.19 | 4.91 / 7.14 / 7.20 | 7.03 ms (142.3) |
| `open_3d_room` | 5.29 / 6.88 / 7.29 | 1.43 / 1.84 / 2.02 | 3.82 / 4.66 / 5.79 | 5.30 ms (188.8) |
| `open_2d_switched` | 3.75 / 5.28 / 5.60 | 1.19 / 1.50 / 1.63 | 2.89 / 3.82 / 4.67 | 4.06 ms (246.4) |

## Checks & pictures
- Native: `tools/native.sh clippy` clean (0 warnings); `cargo test -p ffx-import exits` 6/6 pass; `cargo test -p ffx-unity-core map_jump` 8/8 pass (live archive census above); `tools/native.sh build linux && install-unity linux`.
- Unity (`82de3711`): `tools/unity.sh check` clean; `tools/unity.sh test EditMode RoomGraph` 20/20 pass (3D layout, non-overlap, geography, mesh winding, orbit camera, lock rules, 2D↔3D switch); `tools/unity.sh build linux64 --full` succeeded (0 errors).
- Self-tests (`82de3711`, all PASS, 0 exceptions): `--selftest-room-graph` (plain `x-left` 1920×1080 en: 329 rooms, 414 edges, 23 regions, Spira/Region/Room + Tab 2D switch, story 118; `--graph-keys` & `--graph-pad` on `x-boss`), `--selftest-room-warp` (plain 70→17→104 + room 3 refused, `--warp-keys`, `--warp-pad` on `x-boss`).
- Pictures (`x-left` 1920×1080 en): `.scratch/room-graph-3d/room-graph-3d-spira.png`, `room-graph-3d-besaid.png`, `room-graph-3d-room-card.png`, `room-graph-2d-switched.png`.
- Sweep (`x-left`, `82de3711`): `tools/xleft.sh sweep 7 15 27` 3/3 PASS (exact map/update matches; mean RGB diff 9.250 / 6.903 / 6.668, all within 12/255).

## Leftovers & follow-ups
- `.scratch/room-graph-3d/`: `PROMPT.md`, `REPORT.md`, 4 PNGs (`room-graph-3d-{spira,besaid,room-card}.png`, `room-graph-2d-switched.png`). Remote run folders cleaned (`x-left`, `x-boss`).
- Follow-ups: decode non-story event/`init` predicates for the 196 `unknown` exits; optional runtime-read Spira world-map ground texture.
