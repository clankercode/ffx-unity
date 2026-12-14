ready 08d5f62cc

Ported `ffx-bossbars` (Unlicense/CC0-1.0) to bundled Lua mod `StreamingAssets/mods/boss-bars/` (enabled by default) on **Mod API 14**.

**Shows.** Herald boss bar (themes, epithets, gold/crimson curls, quarter ticks, lazy 1/4-res frosted glass via `HudGlassBackdrop`/`PcMenuBlur` or solid track, heal/drain, lagging ember chip/sparks, banner avoidance), phase gems/final-form transitions, Overdrive sub-blade, helper plates, Lead+row & Peers multi-boss layouts (R7 threat), head-anchored fiend plates (4 styles, compact crowds, depth sort, HUD avoidance), and damage/heal/kill/overkill floats. Real-time across ×1–×4, Remastered/Classic, 16:9/4:3. **HP visibility** (owner decision): Settings › Mods `Show all HP` (default) vs `Only with Sensor/Scan` for bosses and fiends—when hidden, keeps name/epithet, frame/track, and phase marks with no fill, numbers, chip, or HP floats.

**API 14, fonts, priority.** Retained host-animated `ffxu.draw` (`group`/`bar`/`plate`/`text`/`float`/`update`/`remove`/`clear`), `ffxu.ui.settings`, read-only `battle_scene` and `extra_flags` (`docs/modding.md`, `docs/dev-tools.md`; API 1–13 unchanged). SIL OFL 1.1 fonts (`Runtime/UI/Resources/`, OFL texts, `THIRD-PARTY-NOTICES.md`): Cinzel Bold, Barlow Semi Condensed Bold/SemiBold, Rubik SemiBold (Lato+CJK fallback). **Priority:** `ffxu.ui.claim` suppresses lower-priority bar-only `follow` windows (`encounters` HP labels) and fallback enemy OD bar while keeping `encounters`'s field counter; disabling `boss-bars` restores them.

**Visuals (`.scratch/boss-bars/`).** Sheets `contact-bosses.png`, `contact-modes-and-fiends.png`; 14 stills in `stills/` (Yunalesca 16:9/4:3, Seymour Flux, Biran & Yenke Peers/Lead+row, Overdrive Sin, BFA, Geneaux Remastered/Classic/Sensor/×4, Mi'ihen fiends/Sensor, Echuilles+4 compact Sinscales); 60 fps clips `geneaux-polished.mp4`, `yunalesca-hit.mp4`, `fiends-mihen.mp4`, `echuilles-crowd.mp4`.

**Cost (`--exclusive`, `1861x1024 Vulkan`, Geneaux+2 Tentacles, A/B/A/B 8s).** Off→On: `mods` 0.145→0.333 ms (+0.19), `mainWork` 5.05→5.34 ms (+0.29), `render` 1.52→1.56 ms (+0.04), `gpu` 4.16→4.35 ms (+0.19, p95 +0.17), `mods alloc` 5.4→26.0 KB/f (0 B host animation; ~100 KB on 30 Hz MoonSharp proxy ticks). `GPU during the run: others 7.8% on average, 15.8% at most (13:31:52 chrome-headless:15.1,gnome-shell:0.7), over 21 samples; GPU busy 58% on average; shader clock 800-2020 MHz, memory clock 500-875 MHz; box CPU busy 54% on average, 58% at most`.

**Checks.** `native.sh clippy` (0 warnings), `native.sh test linux battle` (68/68), `unity.sh check` ok, EditMode `Mod|Lua|BattleHud|Sensor|Encounter|BossBar` (1532 total, 1506 pass, 0 fail, 26 skip; 12 `BossBarsApi14Tests`), `FloatSortGuard|SelfTestRetapGuard` (10/10). Live `--selftest-boss-bars` PASS (Remastered, Classic, 4:3, ×4, Peers, Lead+row, Sensor, fiends, cost). `sweep 7 15 27`: 3/3 exact (median 6.897/worst 9.426). Both boxes cleaned.

**Follow-ups.** Gate 30 Hz `ModHost.Api2` `Battler()` screen-coord writes; capture live phase-transition/Overkill clips.

**Owner check:** try in build NNN: fight a boss and fiends in Remastered/Classic, verify no duplicate `encounters` HP bars, switch Settings › Mods › Boss bars › HP visibility to `Only with Sensor/Scan` (name/frame/phase marks stay, fill/numbers hide), and disable Boss bars to confirm `encounters` labels return.
