ready b12a961f5

# B272 `battle-info`: Battle statuses while aiming, enemy Overdrive bar, switch portrait weapons, encounters mod HP bar hiding

## Summary

Implemented all four owner bug reports from builds 150–151 (`2026-12-13_1602_mcyt06`, `2026-12-13_1607_mcyt06`, `2026-12-13_1401_kami00_a`, `2026-12-13_1703_maca02`) cleanly in native Rust (`FXBV`), Unity C# battle UI/3D staging, and the Lua mod API + bundled `encounters` mod.

---

## Item 1: Statuses while aiming & Lua `statuses` (`2026-12-13_1602_mcyt06`)

- **Cause**: `SensorView` only rendered decoded Sensor status strings for a single Sensor-revealed enemy (`sensor.ShowInfo`); party members and unscanned enemies showed no lasting statuses while aiming, and the target list (`#targets`) showed no status badges. The native `FXBV` battler record only carried Haste/Slow/KO/Stone flags.
- **Game source**: Battle actor lasting status fields (`upstream/ffx-rust/docs/formats/battle.md`, `TOBtlMakeStatusBuff`):
  - `+0x606` (`u16` bits 0–10: KO, Zombie, Petrify, Poison, Power/Magic/Armor/Mental Break, Confuse, Berserk, Provoke; OR'd with `+0xdcc` KO / `+0xdce` Stone)
  - Bit 11 Threaten gated via `ffx_battle::minor::bridge::ms_get_status_threat(mem, i)` (`+0x606 & 0x800 != 0 && +0x5c6 == 0xff`)
  - `+0x608..=+0x614` (13 nonzero duration bytes: Sleep, Silence, Darkness, Shell, Protect, Reflect, NulTide, NulBlaze, NulShock, NulFrost, Regen, Haste, Slow)
  - `+0x616` (`u16` bits 0–14: Distills, Shield, Boost, Auto-Life, Curse, Defend, Guard, Sentinel, Doom; internal Scan bit 25, unused bit 29, and Eject bit 33 are excluded from display/Lua).
- **Change**:
  - `native/ffx-unity-core/src/battle.rs` & `native/include/ffx_unity_battle.h`: Extended `FXBV` `BATTLER` record from 72 to 80 bytes (self-describing via header byte 40; `VERSION` remains 6 for backward compatibility) with `u64 status_mask` at `+72..+80`.
  - `unity/FFXUnity/Assets/FFXU/Runtime/UI/Battle/BattleStatuses.cs`: Canonical 37-status table (`DisplayMask`, zero-alloc `Collect`, grouped CSS classes).
  - `unity/FFXUnity/Assets/FFXU/Runtime/UI/Battle/BattleModel.cs`: Parses `StatusMask` / `HasStatusMask` when record size >= 80.
  - `unity/FFXUnity/Assets/FFXU/Runtime/UI/Battle/SensorView.cs` & `BattleMenuView.cs` & `ffxu-battle.uss`: Pooled styled status pills in the aiming info strip for any single target (party or enemy, with or without Sensor) and compact pooled badges (`TargetStatusStrip`, up to 4 tags + `+N`) beside each target row in `#targets`, styled for both Remastered and Classic looks.
  - `ModManifest.cs`, `ModState.cs`, `ModHost.cs`, `ModHost.Api2.cs`, `ModRuntime.cs`, `docs/modding.md`: Exposed read-only `statuses` array on each entry of `ffxu.state.battlers` and `ffxu.state.enemies` under Mod API 10 (rebuilt only when the status mask changes, pre-cached `DynValue` strings). Fixed `ModHost.TableConcat` to honor `__index` so `table.concat(b.statuses, ", ")` works on read-only Lua arrays.
  - *API coordination note*: `ffxu-dev` is at API 9 (`cccd04c37`; B270 `ronso-hint` has not yet landed on `ffxu-dev`), so this branch sets `ModManifest.CurrentApi = 10` and `ModHost.BattleInfoApi = 10`. If B270 lands first as API 10, bumping both constants, `encounters/mod.toml`, and `docs/modding.md` to 11 on merge is mechanical.
- **Pictures**:
  - `.scratch/battle-info/item1-aim-status-remastered.png` (cropped & 2× zoomed: Yuna aiming Cure shows `NulBlaze` pill in aiming strip and `N·Fir` / `Def` tags on Yuna, Tidus, Auron in `#targets`)
  - `.scratch/battle-info/item1-aim-status-classic.png` (Classic look)

---

## Item 2: Enemy Overdrive bar (`2026-12-13_1607_mcyt06`)

- **Cause**: FFXU already read `limit` (`+0x5bc`) and `limit_max` (`+0x5bd`) in `battle.rs`, but never exported FFX's enemy gauge visibility gate or rendered an enemy Overdrive gauge in battle UI or `encounters`.
- **Game source**: `TOBtlDrawEnemyLimit` (`0x008933c0`, `h4_e1.rs`) and `MsGetChrLimitBarFlag` (`0x00795250`, `cursor.rs`): shows an enemy Overdrive gauge iff battle is active (`STATUS == 1`), `!dead`, `limit_max > 0`, `actor+0x718 != 0` (`STAT_LIMIT_BAR_FLAG`), `actor+0x719 != 0` (`STAT_LIMIT_BAR_FLAG_CAM`), `actor+0x15 != 0`, `f32(actor+0x40) != 0.0`, and active magic ID is not `0x130` or `0x254`. This single game flag covers Anima (`mcyt06`), Belgemine's/Isaaru's aeons, Sin, Braska's Final Aeon, and Dark Aeons, while staying clear on ordinary enemies.
- **Change**:
  - `native/ffx-unity-core/src/battle.rs`: Added `Battler.flags` bit 6 (`0x40`, `limit_bar`) implementing `MsGetChrLimitBarFlag`.
  - `BattleStatuses.cs` (`EnemyLimitRules.ShouldShow` / `Fill`), `BattleModel.cs` (`BattlerInfo.LimitBar`): Applies the active-battle and `0x130`/`0x254` magic exclusions.
  - `BattleHudView.cs`: Native fallback top-left Overdrive panel (Remastered & Classic, pulsing when full), automatically hidden for an enemy while `encounters` draws it on screen (`EnemyOverdriveCoveredByMod`).
  - `SensorView.cs`: Enemy `OVERDRIVE` bar inside the aiming info box while targeting an enemy with `ShouldShow == true`.
  - `ModHost.Api2.cs` & `StreamingAssets/mods/encounters/main.lua`: Exposes `limit_bar`, `limit`, `limit_max` (enemies only expose `limit`/`limit_max` when `limit_bar` is true); `encounters` renders an Overdrive bar inside its floating `hp<index>` window without leaking unrevealed HP.
- **Pictures**:
  - `.scratch/battle-info/item2-enemy-od-hud.png` (Belgemine's Ixion duel, `--devsave=47 --battle-info-belgemine`: top-left native `Ixion | OVERDRIVE` HUD bar filled at `10/100`)
  - `.scratch/battle-info/item2-enemy-od-aim.png` & `.scratch/battle-info/item2-enemy-od-aim-zoom.png` (aiming at Ixion shows `OVERDRIVE` bar in aiming strip above `"Immune to sensors."`)
  - `.scratch/battle-info/item2-enemy-od-classic.png` (Classic look)
  - `.scratch/battle-info/item2-enemy-od-encounters.png` & `.scratch/battle-info/item2-enemy-od-encounters-crop.png` (`encounters` mod draws `Ixion 5597 / 6000` + `Overdrive` bar, `Belgemine 10 / 10` has no Overdrive bar, native top-left fallback hides cleanly with `hudCount=0`)
  - Ordinary enemies (`--devsave=58 --battle=34,0,0` Larva & Gold Element) verified `EnemyOverdriveCount == 0` and no Overdrive bars shown.

---

## Item 3: Reserve switch portraits with equipped weapons (`2026-12-13_1401_kami00_a`)

- **Cause**: Reserve party members in battle already have their weapon/armour actors loaded in `s.Actors` with `Parent == holderSlot`, but `StateView3D` only staged the holder actor onto `HiddenLayer` (`reservePortrait`) and skipped held gear actors, while `BattlePortraits.DrawCell` left `holderSlot = -1` for reserve cells and rejected `HiddenLayer` held models when `!culled`.
- **Audit of all portrait lists**:
  - `CtbBar` (`BattlePortraits`): already draws held weapons.
  - `PartyPickerView` / `MemberStrip` (`PartyPickerStage`): already draws equipped weapons & armour.
  - `FormationView`: text/stats list only (no 3D portraits).
  - `AeonPreviewPane`: aeons do not equip player weapons.
  - Only `BattleMenuView` Change window (`0xa`) reserve portraits lacked weapons.
- **Change**:
  - `unity/FFXUnity/Assets/FFXU/Runtime/StateView3D.cs`: Stages held weapon/armour actors for reserve holders (`ShouldStageReserveGear`) on `HiddenLayer`; caches holder bones + unskinned leaf sockets (including Wakka's pruned `56 -> 57` under palm `50`) and poses extra bones with `ReserveIdle.Clip`; positions gear in `PlaceReserveGear()` using `PartyPickerStage.GearRoot`, cached `ClassicCharacterPoints` `0x0e`/`0x0f` offsets, `PlaceRigidParts`, `BoneDriver.Rest()`, and `PartyPickerStage.MatchFollow` (Rikku's claws).
  - `unity/FFXUnity/Assets/FFXU/Runtime/UI/Battle/BattlePortraits.cs`: Sets `holderSlot = slot` for reserve cells and allows `HiddenLayer` held models when `culled || isReserve` (`AllowHeldLayer`).
- **Pictures**:
  - `.scratch/battle-info/item3-reserve-weapons-remastered.png` (cropped & 2× zoomed: Auron's katana, Kimahri's lance, and Rikku's claws render cleanly in reserve Change portraits)
  - `.scratch/battle-info/item3-reserve-weapons-classic.png` (Classic look)

---

## Item 4: Encounters mod HP bars & battler visibility API (`2026-12-13_1703_maca02`)

- **Cause**: In `2026-12-13_1703_maca02/snapshot.txt`, Wendigo (`m212`, `Hidden: 0x12`, `Drawn: False`) and both Guado Guardians (`m213`, `Hidden: 0`, `Drawn: False`) were hidden by FFX's battle camera while still physically in front of the camera. `ModRuntime.Screen2` projected `BattlerPoints.Head` without checking actor visibility, reporting `OnScreen = true, InFront = true`, and `ModWindows.Follow` only gated on `InFront` (pinning off-screen enemies to edges between 30 Hz updates).
- **Change**:
  - `unity/FFXUnity/Assets/FFXU/Runtime/Modding/ModRuntime.cs`: Added `IsBattlerActorVisible(Actor, magic, ownCamera)` (uses `GameStateView.Drawn`, plus `CulledByGameCamera`/`CulledByGameFrustum` only for own-camera or wide-aspect frustum un-culling — never `0x12` battle-camera hides or `Drawn == false`) and `BattlerVisibility(...)` (checks head, body, and the head-to-body segment against `[0,1]×[0,1]`, keeping tall on-screen monsters like Gold Element visible while hiding off-screen enemies).
  - `unity/FFXUnity/Assets/FFXU/Runtime/Modding/ModWindows.cs`: `Follow` gates on `OnScreen` so hidden or off-screen enemies hide immediately on that render frame (while tall on-screen monsters whose body is in view stay `OnScreen = true` and clamp to the top margin cleanly).
  - `StreamingAssets/mods/encounters/main.lua`: Closes `hp<index>` whenever `b.x` is `nil`, enemy is dead, or neither `revealed` nor `limit_bar`.
- **Pictures**:
  - `.scratch/battle-info/item4-encounters-onscreen.png` (on-screen: `Larva 1498 / 1498` and top-clamped `Gold Element 1200 / 1200` both shown)
  - `.scratch/battle-info/item4-encounters-hidden.png` (party-focused Cure camera cut: `hiddenOrOffEnemies=2, leakedHpBars=0, totalModWindows=0`, zero floating enemy HP bars)

---

## Tests & Verification

- **Native**: `tools/native.sh clippy`, `tools/native.sh test` (all tests passed, 0 failed, 0 skipped, including new `battler_status_mask_and_limit_bar_flag_roundtrip` testing `status_mask`, `Threaten` gating, `limit_bar` bit `0x40`, all 4 hide conditions, and 80-byte FXBV wire roundtrip), `tools/native.sh build linux`, `tools/native.sh install-unity linux`.
- **EditMode** (`tools/unity.sh test EditMode "BattleInfoTests|SensorTests|BattleUiTests|ModdingTests|FollowPlacementTests|WeaponGroupTests"`): **239/239 passed** (0 failed).
  - New tests in `BattleInfoTests.cs` (each fails without its corresponding change):
    1. `BattleViewParses80ByteBattlerStatusMaskAndLimitBarFlag` — fails without 80-byte FXBV parsing & `BattleStatuses.DisplayMask` filtering.
    2. `SensorViewShowsStatusPillsForPartyAndUnscannedEnemyTargets` — fails without `SensorView` status pills for party/unscanned targets.
    3. `EnemyLimitRulesShowsGaugeOnlyWhenGameFlagAndMagicAllow` — fails without `EnemyLimitRules`.
    4. `SensorViewShowsEnemyOverdriveGaugeOnlyWhenGameFlagIsOn` — fails without `SensorView` enemy OD strip.
    5. `ReservePartyActorGroupCollectsEquippedWeaponsAndArmour` — tests `StateView3D.ShouldStageReserveGear` and `BattlePortraits.AllowHeldLayer` (fails without Item 3 changes).
    6. `BattlerVisibilityHidesBattleCameraHiddenAndOffScreenEnemies` — reproduces `maca02` (`Hidden=0x12, Drawn=false` and `Hidden=0, Drawn=false`), off-screen horizontal culling, and tall-monster preservation (fails without Item 4 changes).
    7. `LuaApiExposesBattlerStatusesAndEnemyOverdriveAndEncountersHidesOffScreen` — tests API 10 `statuses`/`limit_bar`/`limit`/`limit_max`, API 9 gating, `table.concat` on read-only `b.statuses` (actually caught and fixed the `ModHost.TableConcat` `__index` bug before passing), and bundled `encounters` hiding off-screen bars + showing unrevealed OD bars without leaking HP.
- **Compile check**: `tools/unity.sh check` — 0 errors (15 projects).
- **Live player runs** (`x-boss` headless, all 0 exceptions/errors):
  - `--selftest-battle-ux=part2-swap` (`--devsave=51 --battle=34,0,0`): PASS (4/4 reserve portraits ready, idles moving, swap clean).
  - `--selftest-battle-info=all-dev` (`--devsave=58 --battle=34,0,0`): PASS (`ordinary enemy OD count=0`, `cellsWithHeldDraws=3`, `NulBlaze + Defend = 0x1000080000`, `sensorMask=0x80000`, `rowMask=0x80000`, Remastered & Classic shots).
  - `--selftest-battle-info=encounters-hide` (`--devsave=58 --battle=34,0,0`): PASS (`on-screen windows=2` -> party-focused camera cut `hiddenOrOffEnemies=2, leakedHpBars=0, totalModWindows=0`).
  - `--selftest-battle-info=enemy-od --battle-info-belgemine` (`--devsave=47`, both without and with `encounters` mod): PASS (`index=21 limit=10/100`, native HUD `hudCount=1, modShown=0`; with `encounters` `hudCount=0, modShown=2`; aiming `SensorView.EnemyOdShown=true`; Remastered & Classic shots).
- **Privacy**: `python3 -I tools/check-privacy.py` — `privacy: clean`.

## Cost (`x-left`, `--exclusive`, windowed, `--devsave=51 --battle=34,0,0`)

Main-thread work excludes `Gfx.WaitForPresentOnGfxThread` and `WaitForTargetFPS`; GC measured via `AllocCounter.Since` (process Boehm bytes/frame):

- **Baseline (`--no-mods --no-weapon-group`)**: 1,589 frames, mean **3.533 ms**, p95 **5.185 ms**, mean GC **910.7 B/frame**.
  - `GPU during the run: others 0.7% on average, 1.2% at most (18:41:32 gnome-shell:1.2), over 9 samples; GPU busy 32% on average; shader clock 800-800 MHz, memory clock 100-875 MHz; box CPU busy 19% on average, 25% at most`
- **With mods (`--mods`, `encounters` + `lightning-dodges` running, battle-info active)**: 1,594 frames, mean **3.797 ms** (+0.264 ms), p95 **5.432 ms** (+0.247 ms), mean GC **6,237.6 B/frame** (confirming run with `--mods-alloc-log`: 1,590 frames, mean **3.826 ms**, p95 **5.453 ms**, mean GC **6,252.8 B/frame**, of which `ModRuntime` accounted for 5,161 B/frame across 600-frame windows from `encounters`'s pre-existing 30 Hz `update` loop; our new status pill pools, enemy OD HUD, reserve gear caches, and unchanged-status Lua push add 0 B/frame in steady state).
  - `GPU during the run: others 0.6% on average, 1.2% at most (18:40:32 gnome-shell:1.2), over 9 samples; GPU busy 32% on average; shader clock 800-800 MHz, memory clock 100-875 MHz; box CPU busy 20% on average, 27% at most`

## Sweep

`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/battle-info tools/xleft.sh sweep 7 15 27`:
- `7`: PASS, checkpoint matched=True, mean=9.221, 22.2 s
- `15`: PASS, checkpoint matched=True, mean=6.896, 24.6 s
- `27`: PASS, checkpoint matched=True, mean=6.681, 22.6 s
- **3/3 PASS**, 3 exact map/update matches, 3/3 within 12/255 (median 6.896 / worst 9.221).

---

## Owner-Check Text

1. **Statuses while aiming (`mcyt06` / any battle)**: Cast Protect, Shell, Haste, or a Nul* spell on the party (or Poison/Break on an enemy), then open a spell/item/attack target list and move across both party members and enemies. Active lasting statuses appear as compact coloured tags beside each target's name and as full pills in the aiming info box in both Remastered and Classic (F7), with or without Sensor.
2. **Enemy Overdrive bar (`mcyt06` Anima / Belgemine's aeons / ordinary fights)**: Fight Anima at Macalania Temple (`mcyt06`) or Belgemine's aeon duel: Anima/Ixion's Overdrive gauge appears in the top-left HUD (or inside `encounters`'s floating window when `encounters` is enabled, without duplicating the top-left box) and in the aiming strip when targeting them. In ordinary random battles (e.g. Thunder Plains), no enemy Overdrive gauge appears.
3. **Reserve switch portraits (`kami00_a` / any battle with 4+ party members)**: Press L1/Party in battle to open the Change list. Reserve party members (Auron, Kimahri, Rikku, Tidus, Yuna, Wakka) hold their equipped weapons/armour in both Remastered and Classic looks, matching the active CTB portraits.
4. **Encounters mod HP bars (`maca02` / any battle with `encounters` on)**: Enable the bundled `encounters` mod in Settings › Mods and fight with Sensor/Scan. Floating enemy HP bars appear over on-screen enemies (staying clamped inside the top edge for tall enemies like Gold Element) and disappear immediately whenever the battle camera cuts to the party or hides/moves the enemy off-screen.

---

## Files in `.scratch/battle-info/`

- `PROMPT.md`, `STATE.md`, `REPORT.md`
- `item1-aim-status-remastered.png`, `item1-aim-status-classic.png`
- `item2-enemy-od-hud.png`, `item2-enemy-od-aim.png`, `item2-enemy-od-aim-zoom.png`, `item2-enemy-od-classic.png`, `item2-enemy-od-encounters.png`, `item2-enemy-od-encounters-crop.png`
- `item3-reserve-weapons-remastered.png`, `item3-reserve-weapons-classic.png`
- `item4-encounters-onscreen.png`, `item4-encounters-hidden.png`

Both test boxes (`x-left` and `x-boss`) have been cleaned via `tools/xleft.sh clean --all`, and the temporary copy of `ffx_284` on `x-boss` was deleted.
