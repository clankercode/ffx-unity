ready b5fbab6f9

Fixed missing killing-blow damage floats across every enemy role and ported the final (fix3) overkill animation from `ffx-bossbars` for bosses and fiends (all 4 styles, real-time ms, 0 B steady-state allocation).

**Kill damage — cause & fix.** On death (`MsDamageCheckDeath`), FFX clears `STAT_INBATTLE` (`+0xdc8 = 0`) the tick HP hits 0 and can emit `g_BtlNumbers` 1–3 ticks later. Before: `main.lua` dropped `overkill` (`amount == 0`), misclassified vanished `who >= 20` slots, and skipped floats for helpers, `lead_row` co-bosses, and killed lead bosses after `step_primary` swapped lead; `model.lua` ignored vanished bars and never refined `kill_shown` on late damage; `ModHudView` destroyed channels on bar/group removal, `battle == false`, or lost fiend projection. Fixed: `model.lua` completes vanished kills and emits `promote = true` for late overkill/damage refinements (`-125 → -268` in place); `main.lua` floats main, co-boss (Lead+Row & Peers), helper, and fiend channels (preserving `prev_lead_slot`) and shatters peer blades; `ModHudAnim`/`ModHudView` add `HudDetachedFloatPool`, `HudFadeAnim.ShouldHold`, parent+child holds, dead-fiend head pinning, and `promote` on `ffxu.draw.float` (`docs/modding.md`).

**Overkill animation (before → after, fix3).** Before: flat-scale digits, single flash, static `OVERKILL` label, tint-only styles. After: dual elliptical bloom, tapering elliptical ring, fixed-peak sub-pixel 4-stop gradient digits holding during `stamp_ms`, and front-layer rays/embers (`HudOverlayCanvas`, white-hot every 3rd) at 1.0× (boss) / `14.5/21`× (fiend):
- **0 D `crimson` (Crimson Radiance, default):** crimson digits over Cinzel `OVERKILL` behind them (`_underLabelLayer`), growing 16→27 px, widening smoothly, tight halo, dimming behind digits, burning left-to-right into 34 embers (`2.58→3.42 s`).
- **1 A `gold` (Gilded Break):** amber-gold digits, golden bloom/ring, 24 embers, gold strike-in tag.
- **2 B `ember` (Crimson Shatter):** rose-crimson digits, crimson bloom/ring, 28 rays, crimson strike-in tag.
- **3 C `split` (Radiant):** white-gold digits, ivory-gold bloom/ring, 24 rays, white strike-in tag.

**Checks (`b5fbab6f9`).** `tools/unity.sh check`: ok. `tools/unity.sh test EditMode "BossBar|Modding|HudAnim|BattleInfo|Lua"`: **177/177 pass** (detachment/survival, all-role/vanished/late-damage refinement, fix3 fixed-time match, 0 B `AllocCounter`). Live `x-left` (`--selftest-boss-bars`, Vulkan): boss kill (`-32` + Sinscales `-100`), boss overkill Remastered/Classic (`-3,935`), fiend overkill Remastered/Classic (`-268`), late promotion, styles A–D PASS. `sweep 7 15 27`: **3/3 PASS, 3 exact** (median `6.897` / worst `9.332`). Both boxes cleaned; `check-privacy.py` clean.

**Left in `.scratch/bossbar-kill-overkill/` (untracked):** `boss-overkill-{remastered,classic}-crimson.mp4`, `boss-kill-remastered.mp4`, `fiend-overkill-{remastered,classic}-crimson.mp4`, `fiend-kill-remastered.mp4`, `boss-ov-{gold,ember,split}.mp4`, stills `still-boss-{kill,ov-a-gold,ov-b-ember,ov-c-split,ov-d-peak,ov-d-burn}.jpg`, `STATE.md`. **Follow-ups:** none.

**Owner check:** try in build NNN: kill and overkill a boss and fiends in Remastered and Classic, confirm the killing damage plays out over the dead bar/plate, and cycle Settings › Mods › Boss bars › Overkill style across all four looks.
