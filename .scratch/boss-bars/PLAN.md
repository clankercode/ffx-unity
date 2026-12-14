# B320 `boss-bars` Implementation Plan

Porting `ffx-bossbars` (Unlicense OR CC0-1.0) into FFXU as a bundled Lua mod (`StreamingAssets/mods/boss-bars/`, enabled by default) powered by a new retained, host-animated graphics API (**Mod API 14**).

## 1. Feature Mapping (`ffx-bossbars` -> FFXU)

| Original `ffx-bossbars` feature | FFXU mapping |
|---|---|
| **Boss HP bar across top** (name, per-form epithet, tapered hexagonal blade, vertical 3-stop per-boss theme & low-HP color tiers, quarter notches, smooth heal, lagging ember chip + rising sparks, frosted-glass or polished-black track, feathered dark scrim, gold/crimson rules with diamonds & Bezier curls) | Retained API 14 `ffxu.draw` group + `bar` + `text` elements rendered in UI Toolkit via zero-GC batched `MeshGenerationContext` meshes and SDF fonts. Frosted glass reuses `PcMenuBlur.shader` via a lazy 1/4-res URP render pass (`HudGlassPass`) enqueued only on frames a visible glass bar exists. |
| **Phases and forms** (Yunalesca 3 forms, BFA 2 forms; gem lozenge seat on top edge; spent/current/sealed gems; final-form crimson rules/rim/epithet, deepening crimson low-HP tiers, `"FINAL FORM"` watermark; 3.2 s transition: shatter shards, old epithet burn-out, gem ash/ignite, new epithet strike-in, rule flare + sparks, delayed ease-in-out refill sweep, full-bar shine + rim pulse + punch shake) | Lua detects form transitions (max HP change on main boss) and updates `stage` / triggers `refill`; C# host runs the full deterministic real-time animation timeline (no per-frame Lua calls, independent of 30 Hz game ticks and ×1–×4 speed). |
| **Boss Overdrive gauge** beneath the blade (vanilla FFX gradient `#FFD200 -> #FF8A00`, solid `#FF5300` + pulsing halo when full, smooth ease open/close, keeps last value through camera cuts & death; hides game's native enemy OD gauge) | Retained `ffxu.draw.bar` child below the blade + API 14 battler ownership claim (`kind = "od"`, `priority = 10`). `BattleHudView.EnemyOverdriveCoveredByMod` honors API 14 `"od"` claims so the fallback top-left enemy OD gauge hides automatically while boss-bars shows it. |
| **Damage, heal, kill, and overkill floats** (crossfade over bar's HP readout, merge multi-hit combos within 150 ms, stack up to 3, 4 overkill looks with default Crimson Radiance + gliding/widening/burning `"OVERKILL"` actor) | Retained `ffxu.draw.float` triggered by Lua on HP drop/heal/kill/overkill; host animates numbers, crossfade over the bar's HP readout, bloom, rays/embers, ring, shake, and the `"OVERKILL"` actor on real time. Anchored to the bar's HP readout so they complement rather than duplicate FFX's world-space battle damage numbers. |
| **Helpers & co-bosses** (helper ink-plates centered under main bar; co-bosses: Biran & Yenke, Seymour & Anima, Sin/Belgemine/Dark Magus Sisters; Layout C "Lead + row" with slanted parallelogram plates + R7 threat-based primary swaps & KO promotions; Layout D "Peers" with group title + equal blades & lit primary) | Pure Lua boss catalog (`lib/catalog.lua`) and fight state machine (`lib/model.lua`) compute main/co/helper roles, R7 threat primary (using `damage` + `acting_actor`/`acting_command` for Delta Attack), and push declarative `ffxu.draw` targets; host eases layout changes, swap crossfades, and KO-promotion sweeps. |
| **Fiend health plates** over ordinary enemies (4 themes: `ink`, `tile`, `numbers`, `bare`; crowd compact mode with smooth focus expansion; front-to-back depth sort; overlap stacking/fading; HUD avoidance of command menu, CTB, party gauges, help bar, battle camera bar, and boss bar band) | Retained `ffxu.draw.group` (`follow = enemy.index`) + `ffxu.draw.plate`. Host tracks smooth rendered head positions (`BattlerPoints.Head`), depth-sorts, resolves inter-plate stacking/fading and live HUD rect avoidance (querying real `BattleHudView` / `BattleCameraBar` / safe-area bounds plus Remastered/Classic layouts), and smoothly eases expansion and offsets. |
| **Visibility & Fair Play** | Owner decision (2026-12-14): user setting in Settings › Mods (`HP visibility`) with two choices: **`Show all HP`** (default, matching original) and **`Only with Sensor/Scan`** (HP shown when the party has Sensor or the target was Scanned, matching the game's own Sensor rule). Applies to both boss bars and fiend plates. When hidden, still draw the name (and boss epithet), the bar's frame/track and phase marks, with **no HP numbers, no fill, and no HP-revealing floats**. |
| **Priority over `encounters` mod** | API 14 battler ownership (`owns = { battler = idx, kind = "hp_od", priority = 10 }`). While `boss-bars` claims a battler, `ModWindows` suppresses lower-priority `follow` HP/OD windows (the `encounters` HP labels) for that battler while leaving the `encounters` field counter untouched. Turning `boss-bars` off immediately restores the labels. |
| **Settings in Settings › Mods** | API 14 mod settings declaration (`ffxu.ui.settings(defs)`): exposes an expandable settings group for `boss-bars` directly on Settings › Mods (boss bar, HP numbers, HP visibility, helper gap, glass track, tinted glass, overkill look, multi-boss layout, fiend bars, theme, gap, crowd threshold, fiend visibility, expand targeted only, overlap, HUD avoidance, HUD fade), persisted to `<data>/mod-settings/boss-bars.toml` and applied live. |
| **Both looks (Remastered & Classic), aspect ratios, ×1–×4 speed** | Scaling uses `max(0.35, panelHeight / 1080)` inside the panel's safe/full bounds; Classic look adapts accents/track subtlety cleanly and honors Classic battle HUD bounds; all animations run on `Time.unscaledDeltaTime`. |

## 2. Fonts & Licences

Bundled under `unity/FFXUnity/Assets/FFXU/Runtime/UI/Resources/Fonts/` (copied from `ffx-bossbars` with their SIL OFL 1.1 licence files under `Runtime/UI/`, and added to `THIRD-PARTY-NOTICES.md`):
- **Cinzel Bold** (`cinzel`): boss titles, epithets, helper/fiend names, `"FINAL FORM"` watermark, `"OVERKILL"` tag.
- **Barlow Semi Condensed Bold & SemiBold** (`barlow`, `barlow-semibold`): tabular HP numbers, `/ max`, damage/overkill floats.
- **Rubik SemiBold** (`rubik`): available to mods via font registry.
- **Lato Regular / Semibold / Bold** (`lato`, `lato-semibold`, `lato-bold`): existing UI font and automatic fallback (with CJK fallback table attached to all SDF `FontAsset`s).

## 3. Native & State Additions (Read-Only)

1. **`native/ffx-unity-core/src/battle.rs` + C ABI (`abi/core.rs`, `ffx_unity.h`, `FfxGame.cs`)**:
   - Use unused padding byte 11 of `Battler` for `extra_flags` (bit 0: `+0xf5f != 0` overkill flag; bit 1: overkill threshold `+0x5a4 > 0 && +0xf60 <= 0 && NO_OVERKILL == 0`). Zero wire-size change, fully backwards-compatible.
   - Read `battle_scene = ffx_battle::state::bridge::ms_get_battle_scene(&mem)` on `View` and expose `ffxu_battle_scene() -> u32` (0 outside battle), following `ffxu_battle_spoil_models`.
2. **`ModState` / `ModHost` (gated to `api >= 14`; API 1–13 unchanged)**:
   - On `ffxu.state.battlers[i]` / `enemies[i]`: `monster_id` (`0x1000 + mNNN`), `raw_hp`, `raw_max_hp`, `overkill`, `targeted`, `depth`.
   - On `ffxu.state`: `battle_scene`, `acting_actor`, `acting_command`, `battle_menu`, `battle_help`.

## 4. Mod API 14 Design (`ModHost.Api14.cs`, `ModHud*.cs`)

- **`ffxu.draw` namespace** (retained, zero per-frame Lua, host-animated on real time, budgeted like `ffxu.ui`, auto-cleared on battle end / mod stop / reload):
  - `ffxu.draw.group(id, spec)` — screen-anchored or `follow = battler` container with scrim, fade-in/out + hold, slide easing, shake, HUD/overlap avoidance, and `owns` battler ownership claim.
  - `ffxu.draw.bar(id, spec)` — tapered/rounded/slanted gauge with 3-stop vertical or 2-stop horizontal gradient, glass/tinted-glass/solid track, lagging ember chip + sparks, heal lead, quarter ticks/notches, phase gem seat + ignite/ash animations, critical/full pulse, full halo, and form-change shatter + delayed refill sweep + surge.
  - `ffxu.draw.plate(id, spec)` — ink-blade, tile, numbers, bare, or slanted co-boss plate with smart text fitting, compact crowd expansion ease, bottom gradient lip, chip, heal lead, and optional mini OD bar.
  - `ffxu.draw.text(id, spec)` — font-named text (`cinzel`, `barlow`, `barlow-semibold`, `rubik`, `lato`), letter spacing, gradient fill, outline/shadow, optional flanking tapered rules with diamonds & curls, watermark halo, count-up/ease integer display, and phase burn-out / strike-in animations.
  - `ffxu.draw.float(id, spec)` — triggers host-animated floating damage/heal/kill/overkill number (combo merging, stacking, count crossfade, 4 overkill styles including Crimson Radiance's gliding/burning `"OVERKILL"` actor).
  - `ffxu.draw.update(id, patch)`, `ffxu.draw.remove(id)`, `ffxu.draw.clear()`.
- **Battler ownership / priority**: `owns = { battler, kind = "hp"|"od"|"hp_od", priority }` on groups (and `ffxu.ui.claim` / `ffxu.ui.unclaim` / `ffxu.ui.claimed`). Higher priority suppresses lower-priority `follow` HP/OD windows (`ModWindows`) and native enemy OD gauges (`BattleHudView`).
- **Declarative mod settings**: `ffxu.ui.settings(defs)` registers typed rows (`bool`, `choice`, `int`) under Settings › Mods (persisted in `<data>/mod-settings/<id>.toml`, merged at load, live `on_change` callback).

## 5. Bundled Mod Structure (`StreamingAssets/mods/boss-bars/`)

- `mod.toml` (`id = "boss-bars"`, `api = 14`, `enabled = true`, `[settings]` defaults).
- `lib/catalog.lua` — pure boss/helper/co-boss/arena/group/epithet/theme tables (100% of `BossIds`, `HpBarIds`, `HpHerald.TITLES`, `HpGroup`, `HpTheme`).
- `lib/model.lua` — pure battle model (latch, co-boss join, R7 threat primary & Delta Attack split, phase detection, kill/overkill tracking, layout mode & fiend visibility decisions; unit-testable in Lua!).
- `main.lua` — wires settings, events (`battle_start`, `battle_end`, `update`, `damage`, `look_changed`), and updates retained `ffxu.draw` elements only when state changes (zero per-frame Lua).

## 6. Verification & Polish Plan

1. **Native**: `tools/native.sh clippy`, `tools/native.sh test linux` (new tests for `extra_flags` overkill/spent + `battle_scene`), `tools/native.sh build linux`, `tools/native.sh install-unity linux`.
2. **EditMode tests**: `BossBarsApi14Tests.cs` covering API 14 creation/update/remove/reload/battle-end cleanup, real-time animation determinism (chip, heal, phase refill, fade, overkill), priority/ownership suppressing `encounters` HP labels & restoring on disable, settings persistence, pure Lua `catalog.lua` + `model.lua` tests, and zero-allocation per-frame check via `AllocCounter`.
3. **Live self-test (`--selftest-boss-bars`)**: enters boss battle from devsave, verifies boss bar name/HP, drains on damage, verifies `encounters` HP label suppressed while boss-bars is on, passes in Remastered and Classic.
4. **Visual polish & clips on x-left**: 60 fps clips & contact sheets of Sinspawn Ammes, multi-form boss (Yunalesca / Seymour), boss with helpers (Seymour Flux / Geneaux), fiend crowd (Mi'ihen / Sinscales), overkill, and Classic look; inspect visually side-by-side against original screenshots and iterate.
5. **Performance & Sweep**: measure main-thread & GPU cost in busy battle; run `tools/xleft.sh --host x-left sweep 7 15 27`.
