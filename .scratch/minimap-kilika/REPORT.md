ready afd55729

## Root cause
**One primary cause across Kilika (`ptkl01` 43, `ptkl10` 53, woods `klyt00` 18, `klyt01` 65, `ptkl13`/`16`) and Besaid (`bsil00` 70, `bsvr00` 17):** Remastered `FloraMoss` swaps opaque non-cut `FFXU/Classic/Map` materials (height<=700, emissive<=0.25) to `FFXU/Flora/MossMap`, dropped by `MapSurfaces.Of`.
- **`ptkl01` (43):** 127/128 dropped (`m028` docks/stilts 11366t, `m029` bridge 773t, `m031`/`033`/`035` huts 6244t, `m037` boat 318t, `m039` docks/ruins 10602t, `m043` S.S. Winno 3012t, `m045` gangplank 390t).
- **`ptkl10` (53):** 41/42 dropped (`m010` stilts 1920t, `m012` floor 5678t, `m015` walkways 10525t, `m016` ruins 6386t, `m005` hut 252t).
- **`klyt00` (18, OWNER-NOTE-1545): exact same cause** (not slope filter; all 1333 walkmesh tris drew). 29 dropped: **`m023.p1/p8`** (915t, stairs/bridges to Pilgrimage Road), `m004` bridge (619t), `m012` paths (607t), `m024` arches (2528t), `m037` trunks (7662t).
- **`klyt01` (65):** 117/159 (stairs/railings/statues `m027..057`). **`bsil00` (70):** 45/112 (beach/dock/rock). **`bsvr00` (17):** 132/265 (huts/Lodge/**temple steps**).
- **Secondary:** sky domes (`m_DObjKind==1`: `ptkl01` `m023..027`, `ptkl10` `m008/009/026`, `klyt00` `m000..003`, `bsil00` `m071`, `bsvr00` `m030..033`) widened `RoomShell`; outer structures faded early.

## Fixes
- **Geometry (`MapRenderer`, `MapView`, `WalkGeometry`, `MapSurface.shader`):** accept `FFXU/Flora/MossMap`; exclude `DobjKind==1` skies (`MapSurfaces.IsSky`); `Reach` `0.3->0.45` (40..170); fade-start `0.25->0.4`.
- **Room number (`MapSettings`, `MapData`, `MapView`, `ffxu-map.uss`, `OptionsPanel`):** `Map <N> · <shortLevel>` beside title (on by default when `BuildFlavor.IsDev`, off in release), Settings › Interface `"Show room number"`, `--minimap-room-number=on|off`.
- **Blur (`MapBackdrop`, `MapView`, `PcMenuBackdrop`):** Esc-matching `CausticGlass`/`MaskedBlurPass` via `LookPasses`, scaled by `shown*Eased`, off when closed/minimap-only, never stacking with menus.
- **Lua (`ModState`, `ModRuntime`, `ModHost`, `docs/modding.md`):** read-only `ffxu.state.room` (`id`, `level`, `key`, `name`); map rendering stays C# (CommandBuffers/RTs).
- **Review:** 0 P0, 3 P1, 6 P2 fixed in `e69a3acf`.

## Evidence, Cost & Leftovers
- **Shots (`.scratch/minimap-kilika/shots/{before,after}/`; 12/12 after `PASS`, Rem==Cls parts 48/35/46/53/72/75):** `{map43,map53,klyt00,klyt01,bsil00,bsvr00}-{rem,cls}/{minimap,room}.png` (+`after/*/open-3.png`).
- **GPU (`x-left` `--exclusive`, RX 5700 XT Vulkan, `bsil00` 72 parts, blur on, `bench-bsil00.json`), work ms mean/p95/p99:**
  - Closed: main `1.75/2.11/2.43`, render `0.82/1.12/1.19`, GPU `2.15/2.86/3.47` (gap `3.07/3.45/3.79`).
  - Open: main `1.99/2.43/2.68`, render `0.90/1.17/1.29`, GPU `2.44/3.22/3.94` (**+0.29ms**), `0 B/f` (gap `3.46/3.88/4.36`); drag GPU `2.82/3.79/4.44` (+0.67ms).
  - `GPU during the run: others 0.4% on average, 1.1% at most (16:28:09 gnome-shell:1.1), over 28 samples; GPU busy 59% on average; shader clock 800-2020 MHz, memory clock 500-875 MHz; box CPU busy 22% on average, 32% at most`
- **Checks:** `tools/unity.sh check` ok; `tools/unity.sh test EditMode "RoomMapTests|ModdingTests|PcSettingsTests|PcMenuTests|FieldMenuBackdropTests|ResultsBackdropTests"` **224/224**; `python3 -I tools/check-privacy.py` clean; 3-save sweep not run (no shared core/renderer edits).
- **Next/leftovers:** add future swapped map shaders to `MapSurfaces.Of`; B91 may extend `ffxu.state.room`. Kept in `.scratch/minimap-kilika/`: `PROMPT.md`, `OWNER-NOTE-1545.md`, `REPORT.md`, `bench-bsil00.json`, cited `shots/`; temp saves/exports/players/box runs deleted.
