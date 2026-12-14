ready 2d7c53783

# B328 lua-overkill report

## API 15 additions (`docs/modding.md`, `ModManifest.CurrentApi = 15`)

- **Native (`battle.rs`, `ffx_unity_battle.h`):** grew FXBV battler records 80 -> 88 bytes (`+80 i32 overkill_threshold` from `+0x5a4`, `+84 i32 overkill_left` from `+0xf60` clamped `>= 0`; both `0` under `NO_OVERKILL`, non-positive threshold, or party) and added `extra_flags` bit 2 (`SensorHidden`, `MsMenuCheckChrLook == 0`).
- **Battle-wide flags on `ffxu.state`:** `sensor` (`SensorState.PartySensor`), `no_overkill` (`SensorState.NoOverkill`); both `false` outside battle.
- **Per-battler visibility:** kept `revealed` (now respects `SensorHidden` until scanned) and added `scanned` (`BitScan` `+0x616` bit 0 or active Scan window, reset per slot on reinforcement). Kept B320's boolean `overkill`.
- **Consistent gated vs. always-available (`raw_*`) battler numbers** (all updated only when changed, gated to `api >= 15`):

| Value | Gated (`nil` when hidden) | Always available (ignores gate) | Gate | Since |
| --- | --- | --- | --- | --- |
| Current HP | `hp` | `raw_hp` | `revealed` | 1 / 14 |
| Max HP | `max_hp` | `raw_max_hp` | `revealed` | 1 / 14 |
| Current MP | `mp` | `raw_mp` | `revealed` | 1 / 15 |
| Max MP | `max_mp` | `raw_max_mp` | `revealed` | 1 / 15 |
| Overkill threshold | `overkill_threshold` | `raw_overkill_threshold` | `revealed` | 15 / 15 |
| Overkill damage left | `overkill_left` | `raw_overkill_left` | `revealed` | 15 / 15 |
| Overdrive gauge | `limit` | `raw_limit` | `limit_bar` | 11 / 15 |
| Overdrive max | `limit_max` | `raw_limit_max` | `limit_bar` | 11 / 15 |

`statuses` (API 11) is already ungated; live per-battler elements are not yet exposed (static base elements are in `ffxu.data.monster`).

## Checks & Tests

- Native: `tools/native.sh clippy` clean; `tools/native.sh test linux` **735 passed, 0 failed** (4 ignored, 0 game-gated skipped), including new `overkill_threshold_left_no_overkill_party_and_sensor_hidden`; `build linux` + `install-unity` ok.
- Unity: `tools/unity.sh check` (`FFXU compile ok`); EditMode `Modding|Sensor|BattleInfo|ModHost` **173 passed, 0 failed** (1 pre-existing ignored); `BossBarsApi14Tests` **19/19 passed**. New `ModHostApi15OverkillTests` (5 tests) covers 88/80-byte FXBV parsing, `IsRevealed`, a Lua test mod reading every API 15 field across unrevealed/Sensor/Scan/overkill/`NO_OVERKILL`, API 14 isolation, read-only enforcement, and **0 B** steady-frame allocation (`AllocCounter`) with head-motion parity vs. API 14.
- Live (x-left, windowed, API 15 probe mod; logs in `.scratch/lua-overkill/logs/`):
  - Devsave 6 (no Sensor, PASS, 0 errors): `sensor=false no_overkill=false [20 Dingo rev=false scan=false hp=nil/125 mp=nil/10 okt=nil/188 okl=nil/188] [21 Water Flan okt=nil/473 okl=nil/473]`
  - Devsave 10 (no Sensor -> Valefor, PASS, 0 errors): before summon `sensor=false rev=false okt=nil/188`; after Valefor `sensor=true rev=true hp=125/125 mp=10/10 okt=188/188 okl=188/188` (`kernel=188`).
  - Devsave 52 (Sensor + Scan, PASS, 0 errors): Larva `hp=1498/1498 okt=924/924 okl=924/924` -> after 23 HP hit `hp=1475/1475 okl=901/901` -> after Scan `scan=true` (`kernel=924`).
- Sweep `7 15 27` on x-left: **3/3 PASS, 3 exact map/update matches** (means 9.18 / 6.889 / 6.681).
- Cleanup: `x-left` and `x-boss` `clean --all` done; `.build/player` and temporary logs removed. Kept in `.scratch/lua-overkill/`: `PROMPT.md`, `STATE.md`, `REPORT.md`, and `logs/` (the 3 cited live logs).

## Follow-ups

- Expose live per-battler elemental affinities (`+0x5da..+0x5dd`) on `ffxu.state.battlers[i]` with gated/raw twins if a mod needs battle-modified affinities beyond `ffxu.data.monster`.

Owner check: try in build NNN: load an `api = 15` mod that logs `ffxu.state.sensor`, `ffxu.state.no_overkill`, `e.scanned`, `e.overkill_threshold`, `e.raw_overkill_threshold`, and `e.raw_overkill_left` for each enemy in `ffxu.state.enemies`; verify `raw_overkill_threshold` shows before Sensor while `overkill_threshold` stays `nil` until Sensor or Scan reveals the fiend.
