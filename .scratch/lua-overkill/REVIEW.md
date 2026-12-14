land
reviewed head 1179c9b70

# B328 lua-overkill review

## Findings

1. **ABI (80 -> 88 bytes, offsets, clamp): OK.**
   - Every FXBV battler-record reader in the repo reads stride dynamically from header byte 40: `BattleModel.cs` (`size = b[40]`, guards `HasOverkillValues = size >= 88`), `native/ffx-unity-core/tests/{battle_view,ap_share,fast_paths_battle_ab}.rs`, and `BattleUiTests.cs` / `BattleInfoTests.cs` / `BossBarsApi14Tests.cs` / `ModHostApi15OverkillTests.cs`. `ffx_unity_battle.h` and `battle.rs` agree (`BATTLER = 88`, `+80 i32 overkill_threshold`, `+84 i32 overkill_left`, `extra_flags` bit 2 `SensorHidden`). No stale stride constant remains.
   - Offsets verified against `upstream/ffx-rust` (`save_param.rs`, `stat.rs`, `after_damage.rs`, `death.rs`, `flow.rs`) and `native/ffx-unity-core/src/sensor.rs`: `+0x5a4` (`i32` threshold), `+0xf60` (`i32` live overkill counter clamped with `.max(0)`), `+0xf5f` (overkill flag), `NO_OVERKILL` (`0x0112a914`), and `ms_menu_check_chr_look` (`+0x5b8` bit 3 / `MENU_LOOK`). Non-positive thresholds, `NO_OVERKILL`, and party actors (`< FIRST_MONSTER`) all pack `0`.
   - Fixed one stale test comment in `native/ffx-unity-core/src/battle.rs:2917` (`BATTLER=80` -> `BATTLER=88`).

2. **Behaviour change (`revealed` respects `SensorHidden` until scanned): OK.**
   - Audited every bundled mod (`boss-bars` API 14, `encounters` API 11, `capture-helper` API 13, `grant-ap` API 12, `lightning-dodges` API 9, `ronso-hint` API 10) and every C# runtime view (`SensorView`, `BattleHudView`, `BattleInfoSelfTest`, `BossBarsSelfTest`):
     - `boss-bars` (API 14, enabled by default): default `hp_visibility = "all"` ignores `revealed` and reads `raw_hp`/`raw_max_hp`, so nothing shown before is hidden. Under opt-in `hp_visibility = "sensor"` ("Only with Sensor/Scan"), respecting `SensorHidden` fixes a previous leak where Sensor-hidden bosses showed HP before Scan (now matching FFX's own Sensor HUD and `BossBarsSelfTest`).
     - `encounters` (API 11, disabled by default): similarly matches FFX's Sensor/Scan rule on Sensor-hidden foes; normal enemies are unchanged.
     - The other 4 bundled mods and all C# views do not read `ModBattler.Revealed` (`SensorView` already used native `SensorState.ShowInfo`, which respected `SensorHidden`).
   - Old mods (`api < 15`) receive none of the API 15 fields (`sensor`, `no_overkill`, `scanned`, `overkill_threshold`, `raw_*`).

3. **Gating & lifecycle: fixed 1 bug, added missing EditMode coverage.**
   - `ModRuntime.TurnOff()` did not clear `_state.Sensor`, `_state.NoOverkill`, or `_scanned`, so toggling mods off mid-battle and back on outside battle could expose stale `true` values during `TurnOn()` before the first `Read()`. Fixed in `3f70523ae`.
   - Verified gated values (`hp`, `max_hp`, `mp`, `max_mp`, `overkill_threshold`, `overkill_left`, `limit`, `limit_max`) read `nil` when hidden and their `raw_*` twins are always populated numbers; `scanned` resets per slot on reinforcement when `StatusMask` clears `BitScan` (`+0x616` bit 0); outside battle `sensor` and `no_overkill` are `false`. Extracted `ModRuntime.ResolveScanned` and added EditMode tests covering per-slot reinforcement reset, outside-battle false flags, and `revealed` true->false transitions.
   - Note from live Scan run: FFX briefly closes `LIBRA_STATE` 1-2 updates before setting `+0x616` bit 0 (`STAT_LIVE`), causing a 1-2 update `true -> false -> true` flicker on `scanned` during Scan dismissal; latching `ScanOpen` would risk sticking on Scan-immune targets or reinforcements, so reading live `BitScan || ScanOpen` is the right rule.

4. **Cost: OK.**
   - `PushState15` uses `Flag(...)`, `Battler15` guards every `Table.Set` on change (and skips gated writes while hidden), and `ModBattler.Same` covers `Scanned`, `OverkillThreshold`, and `OverkillLeft`. No per-frame string building in `ModHost`. Steady frames allocate 0 blocks / 0 bytes (`AllocCounter`) and match API 14 block-for-block when heads move.

## Fixes

- `3f70523ae` `lane(lua-overkill): clear sensor/scan state on TurnOff and add gating tests` — reset `_state.Sensor`, `_state.NoOverkill`, and `_scanned` in `ModRuntime.TurnOff`; extract `ModRuntime.ResolveScanned` and add EditMode tests for per-slot reinforcement scan reset, outside-battle `false` flags, and `revealed -> hidden` overkill gating transitions.
- `1179c9b70` `lane(lua-overkill): update stale BATTLER=80 comment in battle.rs test` — update stale `BATTLER=80` comment to `BATTLER=88`.

## Checks

- Native: `tools/native.sh clippy` clean; `tools/native.sh test linux` **740 passed, 0 failed, 4 ignored, 0 game-gated skipped**; `tools/native.sh build linux` + `tools/native.sh install-unity linux` ok (installed at `3f70523ae`).
- Unity: `tools/unity.sh check` (`FFXU compile ok`); `tools/unity.sh test EditMode "Modding|Sensor|BattleInfo|ModHost|BossBar|BattleHud"` **196 passed, 0 failed, 1 pre-existing ignored** (all 7 `ModHostApi15OverkillTests` passed).
- Player build & sync: `tools/unity.sh build linux64` succeeded (0 errors); synced to `x-left` (`1179c9b70`).
- Live on `x-left` (windowed, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/lua-overkill-review`, 0 exceptions on every `log-scan.py`):
  - Devsave 6 (no Sensor, `--battle=6,0,0 --selftest-sensor=none` + API 15 probe): **PASS**; field `battle=false sensor=false no_overkill=false`; battle `sensor=false no_overkill=false [20 Dingo rev=false scan=false hp=nil/125 mhp=nil/125 mp=nil/10 mmp=nil/10 lim=nil/0 mlim=nil/100 ok=false okt=nil/188 okl=nil/188] [21 Water Flan ... okt=nil/473 okl=nil/473]`.
  - Devsave 10 (no Sensor -> Valefor Sensor, `--battle=6,0,0 --party=01000504ff020306 --selftest-sensor` + API 15 probe): **PASS**; before Valefor `sensor=false rev=false okt=nil/188 okl=nil/188`; after Valefor `sensor=true rev=true hp=125/125 mp=10/10 okt=188/188 okl=188/188` (`kernel=188`).
  - Devsave 52 (Sensor + Scan, `--battle=34,0,0 --party=03010504ff000206 --selftest-sensor=scan` + API 15 probe): **PASS**; Larva `hp=1498/1498 okt=924/924 okl=924/924` -> after 23 HP hit `hp=1475/1475 okl=901/901` -> next action reset `okl=924/924` -> Scan `scan=true` (`kernel=924`).
  - Boss-bars (`--selftest-boss-bars=boss --battle=11,0,0` Sinspawn Geneaux): devsave 7 (`--boss-bars-sensor`) **PASS** (`boss bar live hp=3000/3000 fill=1.000 chip=1.000 glass=yes groups=2 bars=1 plates=2`, Sensor toggle hid fill/numbers cleanly); devsave 12 (Sensor active) **PASS** (`boss bar live hp=3000/3000 ...`).
- Sweep `7 15 27` on `x-left`: **3/3 PASS**, **3 exact map/update matches**, **3/3 within 12/255**, means **9.224 / 6.888 / 6.681** (median 6.888, worst 9.224).
- Cleanup: `x-left` (`Removed /data/shared/ffxu-runs/lua-overkill-review (671M)`) and `x-boss` cleaned; `.build/player` and temporary local logs/XML/probe removed.

## Follow-ups

- Expose live per-battler elemental affinities (`+0x5da..+0x5dd`) on `ffxu.state.battlers[i]` with gated/raw twins if a mod needs battle-modified affinities beyond `ffxu.data.monster`.

Owner check: try in build NNN: load an `api = 15` mod that logs `ffxu.state.sensor`, `ffxu.state.no_overkill`, `e.scanned`, `e.overkill_threshold`, `e.raw_overkill_threshold`, and `e.raw_overkill_left` for each enemy in `ffxu.state.enemies`; verify `raw_overkill_threshold` shows before Sensor while `overkill_threshold` stays `nil` until Sensor or Scan reveals the fiend.
