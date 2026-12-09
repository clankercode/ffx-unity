review aeon-preview: land with follow-ups
0e9970a7

# Independent review of B189 `aeon-preview`

Reviewed `lane/aeon-preview` (merged with `ffxu-dev` at `ea4003fc`, fixed through `0e9970a7`) against the brief, `upstream/ffx-rust`, native safety, UI placement/lifecycle, cost, and shared `GearComparePane`.

## Findings and fixes

1. **Critical — Magus Sisters (`0x30ff`) broke the entire Summon preview** (fixed in `23377e95`):
   - `native/ffx-unity-core/src/aeon_preview.rs:99-113`, `Runtime/UI/Battle/BattleData.cs:111-123`, `AeonPreviewPane.cs:136-141`, `BattleMenuView.cs:445-448`: `upstream/ffx-rust/crates/ffx-battle/src/menu.rs:166-184` (`MsGetSaveWindow(chr, 5)`) emits `0x30ff` instead of `15..=17` once the Magus Sisters are obtained. Both `summon_cells` and `SummonListOpen` rejected any ID outside `8..=17`, hiding the preview card for *every* aeon on any save with the sisters.
   - Fix: accept `0x30ff` (`MAGUS_SISTERS`), expand it natively to `15..=17` (fitting within `MaxAeons = 10`, wire format unchanged), render a compact pre-allocated three-sister summary card (HP/MP/OD bars, KO/field state matching `turn.rs:472`, and all 8 stats per sister) for `0x30ff`, localize `_odTag` from `OverdrivesCaption`, and add native + EditMode tests (`only_a_summon_list_is_read`, `OnlyAListOfAeonsIsASummonList`, `MagusSistersCellResolvesToCindyWhenThreeSistersArePresent`).
2. **Major — `EnemyModelPreview` trapped in synchronous fallback (0.199 ms/frame) + teardown/hidden-tick leaks** (fixed in `92951c3c`):
   - `Runtime/Debug/EnemyEditor/EnemyModelPreview.cs:130-143, 340-351`: once the synchronous fallback ran once, `MarkDrawn()` set `_drawnFrame = Time.frameCount`, causing `BeforeRendering` to return early *before* updating `_rpFrame`. Every subsequent frame then stayed trapped executing `BuildCommands()` + `Graphics.ExecuteCommandBuffer` synchronously on the main thread inside `AeonPreviewPane.Tick()`, inflating the card's own timed code to `0.1989 ms/frame`.
   - Fix: update `_rpFrame` in `BeforeRendering` whenever URP renders (`OffscreenStage.Allow`), skip redundant `_renderRequested` / `cullingMask` / `visibility` writes, pause offscreen ticks in `AeonPreviewPane.Tick()` when `!_shown && _preview.Ready`, check `style.display` on `Hide()`, and call `_aeon.Dispose()` in `BattleMenuView.Dispose()`. Added `EnemyModelPreviewFallbackTriggersOnlyWhenRenderPipelineIsIdle`. Card's own timed code dropped **14×**, from `0.1989 ms/frame` to **`0.0142 ms/frame`**.
3. **Moderate — Per-update `STATUS_ROM` rescan and per-call FXAE `Vec` allocation** (fixed in `0e9970a7`):
   - `native/ffx-unity-core/src/aeon_preview.rs:116-136, 236`, `battle.rs:1118`, `abi/battle.rs:51-74`: `battle::read` rescanned up to 1024 `STATUS_ROM` records every update while Summon was open, and `ffxu_battle_aeons` allocated a fresh `Vec<u8>` on every call.
   - Fix: cache filtered aeon `(8..=17)` `STATUS_ROM` records per `(rom, list)` pointer inside `Overkills` (reset between battles), and encode into the reused `AEONS` buffer via `encode_into` (skipping re-encode on identical non-zero `update`), achieving zero native allocation after warm-up. Added `status_rom_cache_reuses_records_and_encode_into_reuses_capacity`. Also fixed missing `--headless` in `docs/dev-tools.md:934`.

## Verified sound

- **Native safety & layout:** read-only via `Overlay`, bounded (`MAX_RECORDS = 1024`, `MAX_COMMANDS = 32`, `MAX_LABEL = 64`), panic-safe across FFI (`with_game` uses `catch_unwind`), nothing read outside an open Summon list, and FXAE header/record layout matches byte-for-byte across `ffx_unity_battle.h`, Rust, and C#.
- **Game data accuracy:** verified every battle actor offset (`+0x594/+0x598/+0x5a8..+0x5af/+0x5bb..+0x5bd/+0x5d0/+0x5d4/+0xdc8/+0xdcc`), `MenuSummon_BuildCommandList` command grouping, Grand Summon (`0x3118`, `ms_summon_limit_save` fills gauge on summon and restores on return), Yojimbo (0 MP, 4 commands, no Overdrive), KO'd aeons, and on-field portraits (`ms_free_player` clears `+0xdc8` and chara slot) against `upstream/ffx-rust`.
- **Lifecycle, UI, IL2CPP, GC:** hides immediately on list close, targeting/summon, battle end, and Esc/pause (`BattleHudView.Cover` translates the shared safe container off-screen and `Ui.cs` skips `Battle.Place()`); smooth turning model uses `Time.unscaledDeltaTime` independent of ×1/×2/×4 game speed; C# 9 / IL2CPP-safe; zero GC per frame in steady state.
- **Shared `GearComparePane.cs:141`:** only used by `BattleMenuView` (in-battle Weapon/Armor compare; shop, field equip, and won gear do not use it). Verified live on x-boss with pictures.

## Checks (at `0e9970a7`, after fixes)

- `tools/native.sh clippy`: clean.
- `tools/native.sh test`: **460 passed, 0 failed, 3 ignored** (451 unit + 9 integration; `game-gated tests ran with the game (0 skipped)`).
- `tools/native.sh build linux && tools/native.sh install-unity linux`: built & installed at `0e9970a7`; `nm -D` confirms `ffxu_battle_aeons`.
- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "Battle|Summon|Aeon|Hud|Gear"`: **256/256 passed, 0 failed** (`.scratch/unity-EditMode.jC9wHbwn.xml`, `ffxu-aeon-preview.uss` imported with 0 errors/warnings).
- `tools/unity.sh build linux64`: `Succeeded (0 errors)`.
- Live x-boss checks (`devsave=95 --battle=34,0,0 --party=01000405ff020306`, 0 log errors):
  - Remastered 1920×1080 + `--aeon-cost`: `PASS (9 card(s) (6 aeons by key, 3 by hover) match the game in Remastered at 1920x1080)`.
    - Card shown: render `0.87 / 1.13 ms`, GPU `1.51 / 2.10 ms`; card off: render `0.83 / 1.07 ms`, GPU `1.48 / 2.07 ms` (mean / p95, n=239–240, Vulkan; `mainWork` 0.00 ms on headless recorder).
    - Card's own timed code: **`0.0142 ms/frame`** over 239 frames (down from `0.1989 ms/frame`), 9 text refreshes total.
  - Classic 1024×768 (4:3): `PASS (9 card(s) (6 aeons by key, 3 by hover) match the game in Classic at 1024x768)`.
  - `GearComparePane` (`--selftest-overdrive=weapon --devsave=12 --battle=34,0,0`): `PASS` (4 weapons, 3 comparisons, `beside`, 0 errors).
- `tools/xleft.sh sweep 7 15 27` (x-left): **3/3 PASS**, 3 exact map/update matches, 3/3 within 12/255, median / worst mean RGB diff **6.896 / 9.319** (save 7: 9.319, 15: 6.896, 27: 6.667).

## Pictures inspected

- Lane shots (`.scratch/aeon-preview/shots/`): `fix-rem1080-01-key-Valefor.png`, `fix-rem1080-05-key-Bahamut.png`, `fix-rem1080-06-key-Yojimbo.png`, `fix-rem1080-07-hover-Ixion.png`, `cla1080-06-key-Yojimbo.png`, `fix-cla720-01-key-Valefor.png`, `rem720-01-key-Valefor.png`, `rem2520-01-key-Valefor.png`. All show crisp cards beside the Summon list, clear of help box, party panel, and turn order; 3D models render cleanly; Yojimbo shows `MP 0 / 0`, `Daigoro, Kozuka, Wakizashi, Zanmato`, and `Overdrive —`.
- Review shots (`.scratch/aeon-preview/review-shots/`): `rev1080-01-key-Valefor.png`, `rev1080-06-key-Yojimbo.png` (Remastered 1920×1080 after fixes), `base43-01-key-Valefor.png` (Remastered 4:3 1024×768), `revcla43-01-key-Valefor.png` (Classic 4:3 1024×768 — navy window, square avatar, yellow captions, zero overlap), and `gear-weapon-cell1-remastered-1280x720.png` (`GearComparePane` cleanly beside Tidus's battle Weapon list).

## Owner check

In any battle where Yuna has aeons (including late-game saves with Yojimbo or the Magus Sisters), open Summon or Grand Summon:
- A preview card appears beside the Summon list showing the highlighted aeon's name, smoothly turning 3D model (or live portrait if already on the field), HP/MP/Overdrive bars, all 8 stats, Special Attack, and Overdrive (or all three Magus Sisters when highlighting Magus Sisters).
- Move with keyboard/pad and hover with the mouse; the card follows both, never overlaps the list/help/party/turn order (including 4:3 and 1280×720), switches cleanly to Classic navy style on F7, and disappears immediately on summon, list close, battle end, or Esc.
- Also verify Equip › Weapon/Armor in battle still shows the gear comparison pane beside the list.

## Follow-ups

- Live visual check of the Magus Sisters (`0x30ff`) 3-sister card on a devsave that has obtained Cindy/Sandy/Mindy (unit-tested in native + EditMode; devsave 95 only has Valefor–Yojimbo).
- Compare against FFXU's native Aeons status screen once Triangle › Aeons moves off the unrendered Flash backdrop.
- Expose read-only `battle.aeons()` to Lua mods when battle UI widgets expand.
