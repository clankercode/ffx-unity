land
reviewed head 600546a8b

Independent review of B338 (`bossbar-kill-overkill`, implementer report `6fd189b0e` on `b5fbab6f9`) against `/data/projects/ffx-bossbars` (`HpOverkill.Pure.cs` fix3, `BarRenderer.HpBars.cs`, `HpFloat.Pure.cs`) and the B338 brief. All findings below were fixed with failing-first EditMode tests and verified live on `x-left`.

## Findings & fixes

1. **Phantom, stale, and duplicate kill floats (`46d3522cd`)** — failing-first test `BundledBossBarsKillEdgeCasesNoPhantomStaleOrDuplicateFloats` (failed with 2 phantom floats before the fix):
   - *Phantom fiend kill floats on vanish without damage* (`lib/model.lua`): any fiend leaving `battlers` emitted a `kill` float for `f.hp` even with `dealt == 0` and no overkill cue. This was visibly present in the implementer's own captures (`still-boss-ov-d-peak.jpg`, `still-boss-kill.jpg`), where Sinscales A/B/C/D all showed fake `-100` floats when Sinspawn Echuilles died, and would also fire on Escape, Bribe, Ejection, and Petrify-shatter. Fixed by gating vanished-fiend kills on `dealt > 0 or ok_seen` while holding `pending_kill_hp` for 600 ms to catch delayed `g_BtlNumbers`. Verified live on Sinspawn Echuilles (`devsave=105`, `--battle=9,1,0`): `liveFloats=1` (`-1,099 OVERKILL` on Echuilles only; Sinscales A/B/C/D show clean 0-HP plates with no `-100`).
   - *Party-only target menu killing living fiends* (`lib/model.lua`): `ModRuntime` clears `targetable` on enemies while a party-only target menu (Cure/Potion) is open, which slammed living fiends to `hp = 0, dead = true`. Fixed by checking `(a.hp or 0) > 0 and not a.dead` (`!NotTarget` is already enforced by `info.Listed`).
   - *Stale `dmg_accum` from delayed non-killing `g_BtlNumbers`* (`lib/model.lua`): popups arriving 1–3 ticks after a non-killing HP drop stayed unconsumed and inflated the next hit or kill. Fixed via `pending_hit_rem` absorption and 600 ms cue expiry.
   - *Wave reinforcement reusing a fiend slot* (`lib/model.lua`, `main.lua`): reusing a dead fiend slot with the same `monster_id` left `kill_*`, `fiend_seen`, and `dmg_accum` dirty and did not snap the bar. Fixed with `wave_gen` and a full per-slot reset.
   - *Lead-boss kill + `step_primary` swap + late `promote = true`* (`main.lua`): after `step_primary` swapped the dying lead boss to `co_1`, a late `promote = true` routed to `boss_co_row` instead of `boss`, duplicating the float. Fixed via `last_kill_route[slot]`.

2. **Float holds, pool leaks, Esc pause clock, and multi-float allocation (`d0a30b069`)** — failing-first test `HoldsAndPoolsDoNotLeakAcrossBattleEndReloadClearOrMissedPromote` (failed on `ShouldHold(showPlace: false, ...)` returning `true`, and caught `ModHost.Reload` resetting `Mod.HudClearSeq` to `0`):
   - *Post-battle leak* (`ModHudAnim.cs`, `ModHudView.cs`): `HudFadeAnim.ShouldHold` held groups past `showPlace == false`, and `HudDetachedFloatPool` lacked `ModShow` filtering and battle-end/room-change cleanup. Fixed `ShouldHold` to require `showPlace`, tagged detached entries with `ModShow`, added `ClearBattleOnly()` + battle-only group fade/channel/`HasLastHead` reset on battle end and room change, and gated detached rendering on `Wanted(e.Show, battle, gameMenu)`.
   - *Lua reload & `ffxu.draw.clear()` detached-float leak* (`ModHost.Api14.cs`, `ModHudModel.cs`, `ModHudView.cs`): added monotonic `ModHost._hudClearGen` stamped on every mod load (`Api14`) and `HudClearMod` so pre-reload / pre-clear groups never detach and stale detached floats prune immediately.
   - *Missed `promote = true` spawning duplicate/orphan floats* (`ModHudAnim.cs`, `ModHudView.cs`): `HudFloatChannel.Spawn` now returns early if `promote` finds no live kill slot, and `ConsumeFloats` never spawns screen-center orphans on missed `promote`.
   - *Esc pause expiring real-time animations* (`ModRuntime.cs`, `ModHudView.cs`): added a pausable real-time `_animNow` clock (wall `dt` clamped to 0.25 s, invariant across ×1/×2/×4 game speed, freezes cleanly on `_state.Paused`, and skips `gs.Fade.Update` while paused+hidden so Esc does not erode fade or drop an active overkill).
   - *Multi-group float string thrashing & heat-flash slice relayout* (`ModHudAnim.cs`, `ModHudView.cs`): cached formatted `Text` on `HudFloatChannel.Slot` (0 B/frame across simultaneous multi-group floats) and skipped redundant `ApplyLabelMetrics` on color-only `UpdateGradientSlices` frames during the overkill heat flash.

3. **Overkill animation parity & visual inspection (`600546a8b` adds live overkill cost harness):**
   - Verified all 4 styles (`0 D Crimson Radiance`, `1 A Gilded Break`, `2 B Crimson Shatter`, `3 C Radiant`) against `/data/projects/ffx-bossbars/src/Xertrov.BossBars/Shared/HpOverkill.Pure.cs` (fix3) and `BarRenderer.HpBars.cs`: timing (`dur_ms`, `stamp_ms`, `hold_ms`, `word_dur_ms = 3420`, `word_fade_from = 2580`), scale/glide/widening curves, colors, burst counts (`18 / 18 / 24 / 10`), rings, shake, and 34 burn embers all match. (Note: `REPORT.md` had a text typo stating `24 / 28 / 24` for styles A/B/C; the code matches reference `18 / 24 / 10`.)
   - Inspected zoomed crops of all stills and clips in `.scratch/bossbar-kill-overkill/` plus our fresh Remastered Echuilles captures: crisp gradient digits, properly layered Cinzel `OVERKILL` behind digits, left-to-right burn embers, and clean dead-fiend plates without phantom `-100` floats.

## Checks (on `600546a8b`)

- `tools/unity.sh check`: `FFXU compile ok` (0 errors, 0 new warnings).
- `tools/unity.sh test EditMode "BossBar|Modding|HudAnim|BattleInfo|Lua"`: **179/179 passed, 0 failed, 0 skipped** (`unity-EditMode.RiqVpnFa.xml`).
- Live `x-left` verification (`--selftest-boss-bars=boss --devsave=105 --battle=9,1,0 --boss-bars-overkill`): **PASS** (`Overkill -1099`, `liveFloats=1`, 0 log-scan errors; verified peak & burn screenshots).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/bossbar-kill-overkill-review tools/xleft.sh --host x-left sweep 7 15 27`: **3/3 PASS, 3 exact map/update matches, 3/3 within 12/255**, median / worst mean RGB difference **6.888 / 9.180** (`7: 9.18`, `15: 6.888`, `27: 6.681`).
- Cleaned both boxes (`--host x-left clean --all`, `--host x-boss clean --all`); `python3 -I tools/check-privacy.py` clean.

## Cost (live boss overkill on `x-left`, `--exclusive`, 1861×1024 Vulkan, Sinspawn Echuilles `--devsave=105 --battle=9,1,0`)

- **Steady-state & active animation sampling (`AllocCounter`, EditMode):** **0 B/frame** across 120 frames of active Look D overkill sampling (`OverkillStylesAndWordActorMatchReferenceAtFixedTimes`) and across 120 frames of 4 simultaneous multi-group floats (`HoldsAndPoolsDoNotLeakAcrossBattleEndReloadClearOrMissedPromote`).
- **Remastered (`classic=False`, Look D overkill, uncapped):**
  - `GPU during the run: others 6.7% on average, 18.7% at most (21:09:39 chrome-headless:18.0,gnome-shell:0.7), over 11 samples; GPU busy 39% on average; shader clock 800-825 MHz, memory clock 100-875 MHz; box CPU busy 58% on average, 69% at most`
  - `pre-overkill` (479 frames): `mods` mean **0.471 ms** (p95 1.450), `mainWork` mean **5.034 ms** (p95 7.486), `render` mean **1.445 ms** (p95 1.991), `gpu` mean **4.008 ms** (p95 4.171), `gap` mean 6.265 ms.
  - `overkill-anim` (full 3.42 s, 433 frames, incl. boss-death pyreflies): `mods` mean **0.445 ms** (p95 0.855, p99 1.394), `mainWork` mean **6.399 ms** (p95 9.918), `render` mean **1.775 ms** (p95 2.280), `gpu` mean **4.360 ms** (p95 4.529, **+0.35 ms** vs pre-overkill), `gap` mean 8.008 ms.
  - `overkill-peak` (0–1.0 s, 115 frames): `mods` mean **0.639 ms** (p95 1.370, p99 5.011 first-use pool growth), `mainWork` mean **7.375 ms**, `render` mean **1.880 ms**, `gpu` mean **4.402 ms**.
  - `overkill-burn` (2.58–3.42 s, 109 frames): `mods` mean **0.425 ms** (p95 0.835, p99 0.866), `mainWork` mean **6.220 ms**, `render` mean **1.701 ms**, `gpu` mean **4.465 ms**.
- **Classic (`classic=True`, Look D overkill, uncapped):**
  - `GPU during the run: others 10.6% on average, 15.3% at most (21:11:10 chrome-headless:14.9,gnome-shell:0.4), over 11 samples; GPU busy 27% on average; shader clock 800-800 MHz, memory clock 100-875 MHz; box CPU busy 55% on average, 59% at most`
  - `pre-overkill` (615 frames): `mods` mean **0.422 ms** (p95 1.332), `mainWork` mean **4.153 ms** (p95 6.704), `render` mean **1.021 ms** (p95 1.409), `gpu` mean **1.860 ms** (p95 1.881), `gap` mean 4.884 ms.
  - `overkill-anim` (full 3.42 s, 550 frames): `mods` mean **0.412 ms** (p95 0.798, p99 1.404), `mainWork` mean **5.318 ms** (p95 8.796), `render` mean **1.349 ms** (p95 1.823), `gpu` mean **1.962 ms** (p95 2.037, **+0.10 ms** vs pre-overkill), `gap` mean 6.244 ms.
  - `overkill-peak` (0–1.0 s, 137 frames): `mods` mean **0.606 ms** (p95 1.193, p99 3.180), `mainWork` mean **6.435 ms**, `render` mean **1.407 ms**, `gpu` mean **2.006 ms**.
  - `overkill-burn` (2.58–3.42 s, 133 frames): `mods` mean **0.423 ms** (p95 0.806, p99 0.866), `mainWork` mean **5.382 ms**, `render` mean **1.339 ms**, `gpu` mean **1.935 ms**.

## Follow-ups

- None blocking. Optional polish: pre-warm 8 `_underLabels` on `ModHudView.Attach()` to eliminate the one-time ~3–5 ms p99 spike on the very first Look D overkill of a session.

## Owner check

Try in build NNN: kill and overkill a boss (e.g. Sinspawn Echuilles with Sinscales present) and fiends in Remastered and Classic at ×1 and ×4, press Esc mid-overkill to confirm the animation freezes and resumes cleanly, verify despawned Sinscales show no phantom `-100` floats and nothing remains drawn after the battle ends, and cycle Settings › Mods › Boss bars › Overkill style across all four looks.
