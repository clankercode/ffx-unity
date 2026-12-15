ready 60af14e99

# Lane B432 (`smart-autobattle`) Report

Implemented **Mod API 31** and the bundled **Smarter Autobattle** Lua mod (`unity/FFXUnity/Assets/StreamingAssets/mods/smart-autobattle/`, `api = 31`, enabled by default, not a cheat mod). When F4 auto-battle (`0x0133_d6e0 == 1`) is active, Smarter Autobattle exclusively takes over the game's auto-battle routine with customizable per-character rules, scripts/macros, Omega Ruins Treasure Chest (`m211`) protection, a draggable collapsible in-battle control panel, and per-session JSONL battle logging. Turning off the mod, turning F4 off mid-battle, or disabling/deleting all rules leaves vanilla behavior intact.

## Commits

- `bba67cb68` — `lane(smart-autobattle): add native autobattle takeover and FXAB state`: hooks the eight battle pad functions via `ffx-host`'s `Table`, exposes the `"FXAB"` binary state record (enemies with flying/armored/stealable/chest `m211`/elements, CTB, actor command catalog with `is_steal`/`is_multi`/`is_damaging`/`is_heal`/`power`/`formula`, reserve party with `can_act`/`can_steal`/`can_mug`, `swap_allowed`, `actor_str`/`actor_mag`), and adds `ffxu_autobattle_state`, `ffxu_autobattle_set_override`, and `ffxu_autobattle_submit` (supporting `fallback`, `defend`, `command`, and `swap`), plus 7 native unit tests.
- `cb7b95fa2` — `lane(smart-autobattle): add Mod API 31, draggable windows, and ffxu.files`: adds C# interop (`FfxGame.Battle.cs`, `AutoBattleModel.cs`, `BattleData.cs`), Mod API 31 (`ModHost.Api31.cs`, `ModRuntime.cs`, `ModManifest.cs`, `ModState.cs`, `ModHost.cs`, `ModHost.Api2.cs`) with strict API <= 30 isolation and zero extra GC blocks vs API 30, Classic/Remastered frame refresh on `ModWindows.cs`, sandboxed `ffxu.files` under `<data>/mod-data/<mod_id>/`, and full API 31 documentation in `docs/modding.md`.
- `ace72ff9a` — `lane(smart-autobattle): add bundled Smarter Autobattle Lua mod`: ships `StreamingAssets/mods/smart-autobattle/` (`mod.toml`, `main.lua`, `lib/rules.lua`, `lib/logger.lua`, `lib/ui.lua`, and profiles `default.txt`, `steal-first.txt`, `boss-safe.txt`, `plain.txt`).
- `7c690942f` — `lane(smart-autobattle): add EditMode tests and live self-test`: adds 12 EditMode tests (`SmartAutobattleTests.cs`), updates `ModdingTests.cs` / `ModdingToastFitTests.cs`, and adds `SmartAutobattleSelfTest.cs`.
- `2b7ffcbdc` — `lane(smart-autobattle): merge ffxu-dev (API 28 mix-tracker and WindowDrag)`: merges `ffxu-dev`, adopting shared API 28 `WindowDrag` for draggable windows while preserving API 31 and Classic/Remastered frame refresh.
- `f4ce68c57` — `lane(smart-autobattle): harden f4off manual handover check`: waits for the manual battle menu slide-in after F4 turns off and verifies Confirm opens the target picker and executes a manual turn.
- `60af14e99` — `lane(smart-autobattle): merge ffxu-dev (API 29 grant-spheres)`: merges latest `ffxu-dev` (`6a3560fad`), keeping `CurrentApi = 31` and documenting API 29 and API 31 side by side.

## Brief & Owner Notes Coverage

### Owner Note 1 (Mod API 31 + Lua-first architecture)
- Built as a bundled Lua mod backed by **Mod API 31** (`ModManifest.CurrentApi = 31`; isolated from API <= 30):
  - `ffxu.state.auto_battle` (read-only bool) and events `autobattle_changed(on)` and `autobattle_turn(turn_seq, actor)`.
  - `ffxu.autobattle`: `take_over(on)`, `owner()`, `state()`, `choose(turn_seq, choice)`, `register_condition(name, fn)`, `unregister_condition(name)`, `conditions()`, `eval_condition(name, ctx)`.
  - Enemy trait fields on `ffxu.state.battlers` / `ffxu.state.enemies`: `flying`, `armored`, `stealable`, `chest`, `evasion`, `steal_count`, `steal_chance`, `weak`, `absorb`, `immune`, `half` (0 extra GC blocks per steady update vs API 30, verified by `BattleInfoTests`).
  - `ffxu.files`: sandboxed per-mod data folder `<data>/mod-data/<mod_id>/` (`list`, `read`, `write`, `append`, `delete`, `read_bundled`) with path-traversal, symlink, extension (`.txt`/`.toml`/`.json`/`.jsonl`), file-count (64), and size caps (256 KiB / 2 MiB logs).
  - Reuses shared API 28 `WindowDrag` (`draggable`, `drag_x`, `drag_y`, `on_move`), extended in `ModWindows.cs` so default-style mod windows refresh cleanly across live F7 Remastered/Classic switches.
  - All new APIs and isolation guarantees are documented in `docs/modding.md` under **API version 31**.

### Brief items 1–7
1. **Bundled mod, enabled by default (`enabled = true`, not a cheat mod)**: safe to ship on by default because it is completely dormant until the player presses F4, allocates `0 B/frame` when idle (no `frame` or `update` handler), and holds exclusive takeover via `ffxu.autobattle.take_over(true)` (automatically released if unloaded/reloaded/stopped).
2. **Data-driven rules engine (`lib/rules.lua`)**: ordered per-character `on|off <id> | <character> | <when> | <action> | <target>` rules parsed from human-editable `.txt` files (`profiles/*.txt`), first match wins, then `mode = "fallback"`. Supports `enemy_flying`, `enemy_armored`, `enemy_stealable`, `enemy_weak:<elem>`, `enemy_hp_below:<pct>`, `ally_hp_below:<pct>`, `cmd_available:<name>`, `turn ==|<=|>=|<|> N`, `chest_stealable`, `chest_needs_thief`, `chest_last_fiend`, and cross-mod `custom:<name>` hooks; actions `cmd:<name|id>`, `defend`, `swap:thief`, `steal_chest`, `steal_prefer_mug`, `fallback`; targets `default`, `first`, `lowest_hp`, `flyer`, `armored`, `stealable`, `chest`, `ally_lowest_hp`, `weak:<elem>`, `enemy:<name>`.
3. **Default rules (`profiles/default.txt`)**: every rule is individually toggleable or deletable in-game; turning all off (or selecting `plain`) submits `mode = "fallback"`. Includes Owner Note 2 chest rules + Rikku Mug (once learned, else Attack) + Wakka flyers first + Auron armored fiends first.
4. **Scripts/macros & cross-mod hooks**: `turn == N` sequence rules (e.g. `profiles/steal-first.txt`) and `ffxu.autobattle.register_condition` / `eval_condition` marshalling plain read-only tables across mod sandboxes.
5. **In-battle window (`lib/ui.lua`)**: opens top-right (`avoid_hud = true`, clear of the bottom command menu) while F4 is on in battle; draggable + collapsible with persisted position/fold in `ffxu.store`; Pause/Resume (`P`), Step 1 Turn (`O`), profile switcher, quick rule toggles (`1`–`9` or click), mouse/keys/gamepad, and both Remastered and Classic looks.
6. **JSONL battle log, Battle Stats & Suggestions (`lib/logger.lua`)**: writes `<data>/mod-data/smart-autobattle/logs/session-YYYYMMDD-HHMMSS.jsonl` with per-turn and battle-summary rows (plus optional `log_vanilla` setting); shows last-20 Battle Stats and non-auto-applied Suggestions (`"Rikku's Steal failed ..."` / `"Wakka missed flyers ..."`) under Esc › Mods › Smarter Autobattle with explicit Add Rule buttons.
7. **Fallback equivalence proof**:
   - Native unit tests (`fallback_main_matches_ported_vanilla_autobattle` and `fallback_target_matches_ported_vanilla_target_pad`) verify our fallback path invokes the exact ported vanilla `TOBtlGetMainPad` + `TOBtlGetTargetPad` behavior.
   - Live side-by-side comparison on `--devsave=110 --battle=88,0,1 --party=06040200010305ff` (3 enemies: Halma A [20], Spirit [21], Halma B [22]):
     - `fallback-vanilla` (`--no-mods`): `#1 Rikku 0x3000 -> 0x100000`, `#2 Rikku 0x3000 -> 0x100000`, `#3 Wakka 0x3000 -> 0x100000`, `#4 Auron 0x3000 -> 0x100000`
     - `fallback-mod` (`--mods`, all rules OFF): `#1 Rikku 0x3000 -> 0x100000`, `#2 Rikku 0x3000 -> 0x100000`, `#3 Wakka 0x3000 -> 0x100000`, `#4 Auron 0x3000 -> 0x100000` (**4/4 identical**; whereas with default rules ON, Wakka picks `0x200000` Spirit [flyer]!).

### Owner Note 2 (Treasure Chest `m211` default rules)
Detected natively via `monster_id == 0x10d3` (`TRAIT_CHEST`, matching B419 `MimicLookSelfTest`) and `alive && steal_count == 0` (`TRAIT_STEALABLE`):
1. **Steal, never attack or AoE (`chest_steal` + chest guard)**: while a chest is stealable, only Steal/Mug can target it; damaging AoE/multi-target commands (`CMD_IS_MULTI` + `CMD_IS_DAMAGING`) are skipped and single-target attacks are redirected away from the chest (or Defend if no other enemy exists).
2. **Swap in a healthy reserve thief (`chest_swap`, `swap:thief`)**: if the active actor lacks Steal/Mug and `swap_allowed` is true, submits `mode = "swap"` via the game's Change window (`0x3002`) for a reserve member with `can_act && !dead && !stone && (can_steal || can_mug)` (preferring Rikku if tied). Never swaps in a KO'd or incapacitated member.
3. **Don't kill the last non-chest fiend (`chest_protect`, `chest_last_fiend`)**: when `non_chest_count == 1` while a stealable chest is present, non-thieves Defend whenever `would_kill_enemy` is true — judged conservatively as: enemy HP is unrevealed (`hp == nil`, no Sensor/Scan), OR revealed `hp <= estimate_max_damage(actor_str, actor_mag, cmd)` (FFX physical base `(str^3 / 32 + 32) * power / 16 * 2.0` for crit/variance, magical base `power * (mag^2 / 6 + power) / 4 * 1.5` for weakness/variance, floor 100, fallback 9999 for unknown formulas).
4. **Resume normal rules once done**: as soon as `steal_count > 0`, the chest dies/opens, or it transforms into a Mimic (`m251`/`m252`/`m253`/`m256`, `chest == false`), `stealable_chest` becomes `nil` and normal rules apply.

## Verification

### Automated Tests
- **Native Rust**:
  - `tools/native.sh clippy`: **0 warnings / 0 errors**.
  - `tools/native.sh test linux -p ffx-unity-core --lib autobattle`: **7 passed, 0 failed**.
  - `tools/native.sh build linux && tools/native.sh install-unity linux`: succeeded (`ffxu_autobattle_state`, `ffxu_autobattle_set_override`, `ffxu_autobattle_submit` exported).
- **Unity EditMode**:
  - Post-API 28 merge (`2b7ffcbdc`): `SmartAutobattle|MixTracker|Autobattle|BattleMenu|Booster|Modding|ModActions|BattleInfo|Sensor|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests` — **345 passed, 0 failed, 1 skipped** (`SensorTests.KernelOverkillReadsTheMonsterRecordsStatOverkill` skipped without `FFX_GAME_DIR`). Includes all 12 `SmartAutobattleTests`, `BattleInfoTests` 0-extra-blocks API 31 vs 30 check, `ModdingToastFitTests` (27 bundled toasts), and all source-scan guards.
  - Post-API 29 merge (`60af14e99`): same filter — **356 passed, 0 failed, 1 skipped, 3 inconclusive** (the 3 `Inconclusive` results came only from `RealDataIsolation` observing an unrelated live desktop FFXU player running during the test pass; 0 failures across all 360 tests).

### Live Verification (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/smart-autobattle`, `--mute --assume-focus`, developer saves only)
All runs scanned with `log-scan.py`: **0 exception/error lines** in every run. Remote run folders cleaned on both `x-left` and `x-boss` (`clean --all`).
1. **Default rules + flyer & armored + drag + both looks + JSONL log** (`--devsave=110 --battle=88,0,1 --party=06040200010305ff --mods --selftest-smart-autobattle=defaults`, Omega Ruins Halma A [armored] + Spirit [flying] + Halma B [armored]):
   - **PASS** — Wakka targeted Spirit (`wakka_flyer`, `0x200000`), Auron targeted Halma A (`auron_armored`, `0x100000`), Rikku (no Mug on save 110) fell back cleanly to Attack (`0x100000`); window dragged `(1274,60)->(1094,140)`; JSONL written (`4` turn rows with rule names & localized enemy names).
   - Also verified on `--devsave=110 --battle=17,0,1` (Luca Garuda, full battle-to-victory JSONL with `turn` + `battle` summary rows).
2. **Side-by-side fallback equivalence** (`--devsave=110 --battle=88,0,1 --party=06040200010305ff`):
   - `fallback-vanilla` (`--no-mods`): **PASS**, 4 actions.
   - `fallback-mod` (`--mods`, all rules OFF): **PASS**, 4 actions — **4/4 bit-for-bit identical picks** (`actor`, `cmd`, `targets`).
3. **F4 off mid-battle handover** (`--devsave=110 --battle=88,0,2 --party=06040200010305ff --mods --selftest-smart-autobattle=f4off`):
   - **PASS** (`autoActions=1 manualMenu=True targetOpened=True manualActed=True`) — panel closed immediately on F4 off and manual battle controls opened Target and executed a turn cleanly.
4. **Treasure Chest `m211` live battle** (`--devsave=110 --battle=88,0,12 --party=00040206010305ff --mods --selftest-smart-autobattle=chest`, Omega Ruins Zaurus + Treasure Chest `m211` with Rikku in reserve):
   - **PASS** (`chestIdx=21 rikkuActed=True chestStolen=True actions=2`) — Tidus swapped in Rikku via Change (`chest_swap`), Rikku immediately used `Steal (0x3016)` on Treasure Chest `m211` (`0x200000`, `chest_steal`), zero non-steal actions targeted the chest.

### Stills & Logs Kept in `.scratch/smart-autobattle/`
- `.scratch/smart-autobattle/stills/defaults_8801_rem.png` (Remastered, top-right default position, clear of command menu)
- `.scratch/smart-autobattle/stills/defaults_8801_drag_rem.png` (Remastered, dragged left/down)
- `.scratch/smart-autobattle/stills/defaults_8801_drag_cla.png` (Classic look, dragged)
- `.scratch/smart-autobattle/stills/chest_8812_rem.png` (Omega Ruins Zaurus + Treasure Chest `m211` mid-Steal after Rikku swap)
- `.scratch/smart-autobattle/logs/session-8801-defaults.jsonl` and `.scratch/smart-autobattle/logs/session-1701-defaults.jsonl`

## Follow-ups
- None blocking landing. Optional future enhancement: an in-game modal text box for typing brand-new custom rule expressions (currently rules can be toggled, reordered, deleted, restored, added from presets, or edited directly in `<data>/mod-data/smart-autobattle/profiles/*.txt` and reloaded in-game with one click).
- Note on API numbering: API 30 remains reserved for sibling lane B431; `smart-autobattle` uses API 31 as agreed in the brief.
