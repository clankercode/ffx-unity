ready b25c536d7

## Cause & Audit

1. **Instant fog pop:** B371's `MapRenderer.SetFog` rebuilt and uploaded `_fogSmoothTex` directly from each new 64×64 native bitmap, replacing the mask in one frame so newly revealed cells popped in at once.
2. **Fog-of-war room census (`upstream/ffx-rust`):** Re-audited `guide::object::FOG` (`guide + 0x70`), `rcbgGuideSetWalkFog` (`0x0091ce50`), `rcbgGuideUpdateEx` (`0x0091da80`), and `g_SaveWalkMap` (`0x0112ff9c`, save `+0x350c`, `0x800` = `4 × 0x200` bytes). No other path writes `guide + 0x70`. Exactly four field rooms keep walk fog:

| Event map ID | Map # | Level | Area |
| --- | ---: | --- | --- |
| `0x246` | 203 | `sins02` | Inside Sin — Sea of Sorrow |
| `0x248` | 204 | `sins04` | Inside Sin — City of Dying Dreams |
| `0x24e` | 258 | `omeg00` | Omega Ruins |
| `0x24f` | 271 | `omeg01` | Omega Ruins |

3. **Classic reveal audit:** `rcbgGuideUpdateWalk` (`0x0091ecb0`, `upstream/ffx-rust/crates/ffx-field/src/guide.rs`) reads the raw 1-bit cells of `guide + 0x70` every frame and emits binary stencil/depth quads (`0` vs `2^32 - 1`) with no timer or fade. Classic therefore stays instant to match the game.
4. **Settings label & Map section header:** On Settings › Interface, the standalone `SectionHeader("Map")` had no closing section header below it, so unrelated rows (`Vanilla sphere grid bg`, `Subtitle background`, `Subtitle speaker`, `Subtitle size`, `Autosave indicator`) visually appeared inside "Map". Prefixing both map rows (`"Minimap: fog of war"` and `"Minimap: room number"`, matching the `"Subtitle ..."` group) makes the standalone "Map" header redundant and removing it fixes the visual grouping.
5. **Lua:** Stayed in C# because the animated mask upload lives in `MapRenderer`'s GPU command-buffer path and the Settings row description slot lives in `OptionsPanel`'s UI Toolkit tree; `ffxu.map.fog()` (API 19) already exposes live fog state and revealed share to Lua (`docs/modding.md` updated for the new setting name).

## Changes

- `7d90f99ec` `lane(fog-reveal): animate Remastered minimap fog reveal on real time` — Added `MapFogRevealState` (`MapFog.cs`) for per-texel smoothstep reveal fades (0.5 s real time via `Time.realtimeSinceStartupAsDouble`, independent of game speed) wired through `MapRenderer.SetFog`/`TickFog` and `MapView` across the minimap, `M` room map, and Esc still (`FogUiRevision++` while animating). Consecutive reveals keep independent per-texel start times without restarting earlier cells; room loads, save loads (including bit losses via `BitmapLostBits`), look switches, and toggling fog on snap immediately. Lazy-allocated only in Remastered fog rooms; O(1) no-op and 0 B/frame when settled or in no-fog rooms. Classic stays instant. Added `--map-fog-clip` to `MapSelfTest.cs` and updated `Runtime/Map/README.md`.
- `64ff934d4` `lane(fog-reveal): rename minimap rows and add row description slot` — Renamed `"Fog of war"` → `"Minimap: fog of war"` and `"Show room number"` → `"Minimap: room number"`, removed the standalone `"Map"` header, and added an optional wrapped description slot (`AttachDescription`, `.pc-setting-desc` in `pc-menu.uss`) shared across `ChoiceRow`, `Choice`, `Audio`, `ScaleRow`, and `SubtitleScaleRow` (fixed in flow so scrolling/selection never shifts rows, hides with `row.Visible`, scrolled into view alongside its row). Applied on `"Minimap: fog of war"`: `"Only inside Sin and the Omega Ruins: hides the parts of the map you haven't walked yet."` Updated `docs/modding.md` and EditMode tests.
- `b25c536d7` `lane(fog-reveal): keep already-revealed edge markers opaque during fade` — Caught on the live `sins02` 60 fps clip: an already-revealed exit diamond on the blurred boundary dipped while neighbouring cells faded in. Added `MapFogRevealState.SampleRevealProgress` / `MapRenderer.SampleFogMarkerAlpha` so settled or already-visible edge texels return 1.0 while brand-new revealed markers fade 0→1 smoothly. Added regression test `AlreadyRevealedEdgeMarkerStaysAtFullAlphaWhileNewCellFadesIn`.

## Tests That Failed First

Run before runtime changes (`tools/unity.sh test EditMode "MapFogTests"`): 14 total, 12 passed, 2 failed:
- `RemasteredRevealDoesNotPopInstantlyWhileOldCellsStayShownAndRoomLoadSnaps`: failed (`Expected: less than 20, But was: 230` — newly revealed cell popped immediately instead of fading).
- `OptionsPanelInterfacePageHasFogOfWarToggleAndHonoursCliPin`: failed (`Expected: True, But was: False` — row was still `"Fog of war"` with no `.pc-setting-desc` description).

## Pictures & Clips Inspected (`.scratch/fog-reveal/evidence/`)

- `settings-16x9.png` (1920×1080, 100% scale, x-boss): Settings › Interface shows `"Minimap: fog of war"` (`[ Off ] [ On ]`, focused) with smaller dimmer sea-glass description `"Only inside Sin and the Omega Ruins: hides the parts of the map you haven't walked yet."` aligned directly below it, followed by `"Minimap: room number"` and `"Vanilla sphere grid bg"` with no misleading `"Map"` header.
- `settings-uiscale2.png` (1920×1080, `--ui-scale=2` clamped to 162% top landscape scale, x-boss): `"Minimap: fog of war"` and `[ Off ] [ On ]` stay single-line without truncation; description sits cleanly beneath it with zero clipping or overlap (and EditMode Yoga tests verify multi-line wrapping at narrow/raw-scale-2 widths and layout invariance under cursor moves).
- `strip-before-remastered.png` / `before-remastered.mp4` (`sins02`, 60 fps, 254 frames, 0 skipped, `bits 9→19`, x-left): newly revealed corridor lobes pop in abruptly in a single frame.
- `strip-after-remastered.png` / `after-remastered.mp4` (`sins02`, 60 fps, 254 frames, 0 skipped, 92 animated frames, `bits 9→20`, x-left): mist recedes smoothly down the path across consecutive cells over ~0.5 s per cell; the already-revealed north exit diamond stays solid bright gold with zero dip.
- `strip-after-classic.png` / `after-classic.mp4` (`sins02`, 60 fps, 255 frames, 0 skipped, 0 animated frames, `bits 9→20`, x-left): crisp 40-unit cells update instantaneously, matching the game.
- `after-remastered-room.png`, `after-remastered-esc.png`, `after-classic-room.png` (`--map-fog-check`, `sins02`, x-boss): Remastered room map and Esc still show soft sea-glass mist around the revealed corridor; Classic room map shows crisp stepped cells.

## Cost (`x-left --exclusive`, 1861×1024 Vulkan, RX 5700 XT; mean / p95 ms; 0.0 B/frame everywhere)

- **Fog room `sins02` (devsave 109, `b25c536d7`):**
  - `running, no map`: main_work 2.213 / 5.792, render 1.359 / 2.076, GPU 2.535 / 3.820 (gap 3.652 / 7.135)
  - `minimap, standing`: main_work 2.392 / 5.843, render 1.318 / 2.006, GPU 2.642 / 3.577 (gap 3.888 / 6.927; +0.176 GPU vs avg baseline 2.466)
  - `minimap, walking`: main_work 2.424 / 6.298, render 1.447 / 2.095, GPU 2.705 / 3.484 (gap 3.991 / 7.701; +0.239 GPU vs avg baseline)
  - `minimap, room redrawn every frame`: main_work 2.567 / 6.468, render 1.480 / 2.108, GPU 2.856 / 3.564 (gap 4.235 / 8.054)
  - `room map`: main_work 1.987 / 2.664, render 1.609 / 2.148, GPU 2.716 / 4.129 (gap 3.892 / 4.602; +0.363 GPU vs held 2.353)
  - `GPU during the run: others 0.4% on average, 1.1% at most (19:28:54 gnome-shell:1.1), over 30 samples; GPU busy 59% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 23% on average, 32% at most`
- **No-fog room `bsil00` (devsave 7, `b25c536d7`, unchanged vs B371):**
  - `running, no map`: main_work 2.633 / 4.368, render 1.134 / 1.538, GPU 3.036 / 4.261 (gap 4.199 / 5.743)
  - `minimap, standing`: main_work 2.818 / 4.508, render 1.170 / 1.627, GPU 3.189 / 4.887 (gap 4.439 / 5.855; +0.139 GPU vs avg baseline 3.050, identical to B371's +0.139)
  - `minimap, walking`: main_work 2.834 / 4.614, render 1.169 / 1.592, GPU 3.246 / 4.953 (gap 4.539 / 6.097; +0.196 GPU vs avg baseline, vs B371's +0.191)
  - `room map`: main_work 2.492 / 3.110, render 1.227 / 1.577, GPU 3.115 / 3.602 (gap 4.337 / 5.029; +0.321 GPU vs held 2.794)
  - `GPU during the run: others 0.4% on average, 1.1% at most (19:27:16 gnome-shell:1.1), over 30 samples; GPU busy 60% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 24% on average, 33% at most`
- **Memory:** `MapFogRevealState` (~320 KB of float arrays) is lazy-allocated only in Remastered fog rooms (0 B on no-fog rooms and Classic); 0.0 B/frame allocated across all phases and verified by `FogRevealAnimatorAllocatesZeroBytesPerFrameAndWhenSettled`.

## Checks

- `tools/unity.sh check` (on `b25c536d7`): `FFXU compile ok` (exit 0).
- `tools/unity.sh test EditMode "Map|Minimap|Fog|PcSettings|Options|SettingsChoiceGroups|PcMenu|UssStyleSheet"`: 401 total, 398 passed, 0 failed, 3 unrelated RigMap skipped (exit 0).
- `tools/unity.sh test EditMode "Map|Minimap|Fog|PcSettings|Options"` (on `b25c536d7`): 283 total, 280 passed, 0 failed, 3 unrelated RigMap skipped (exit 0).
- `tools/unity.sh build linux64` (on `b25c536d7`): `FFXU build linux64: Succeeded (0 errors)` (exit 0).
- Live `--map-fog-check` (`sins02`, `devsave 108 --map-jump=203,1`, x-boss): PASS (`before=9 walk1=51 hiddenWalk2=98 reload=98 share=0.143`, `passWhenOff=False passWhenOn=True`, 0 exceptions).
- Live 60 fps clips (`sins02`, `devsave 108 --map-jump=203,1`, x-left, `b25c536d7`): `before-remastered` PASS (`9→19`, 254f, 0 skipped), `after-remastered` PASS (`9→20`, 254f, 0 skipped, 92 anim frames), `after-classic` PASS (`9→20`, 255f, 0 skipped, 0 anim frames).
- Live Settings › Interface shots (`1920x1080`, `--ui-scale=1` and `--ui-scale=2`, x-boss): PASS, 0 exceptions.
- `tools/xleft.sh sweep 7 15 27` (`b25c536d7`): 3/3 PASS, 3 exact map/update matches (`9.184 / 6.893 / 6.681`), exit 0.
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- Cleanup: `x-left` and `x-boss` boxes cleaned (`clean --all`); temp `.scratch/` logs/XML/JPEGs removed; only `.scratch/fog-reveal/evidence/` (cited MP4s & PNGs, 24 MB) and `.scratch/fog-reveal/REPORT.md` remain.
