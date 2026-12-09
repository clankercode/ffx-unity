review menus-2: land
3ad4f95a

# B182 menus-2: independent review

Reviewed `lane/menus-2` (original code `d3873216`, report `9f807ce0`), audited all 33 changed files, owner reports, and `after/` screenshots, merged `ffxu-dev` (`8d12a499`), fixed 5 bugs in separate commits with regression tests, and verified native, Unity EditMode, live x-boss self-tests, and x-left `sweep 7 15 27`.

## Findings and fixes

1. **Fixed (`28a547fd`) — Per-update/per-call heap allocations in `spoil_gear.rs`, partial-record copy in `abi/battle.rs`, and missing null guard in `FfxGame.Battle.cs` (`native/ffx-unity-core/src/spoil_gear.rs:60,84,153`, `native/ffx-unity-core/src/abi/battle.rs:54-70`, `unity/FFXUnity/Assets/FFXU/Interop/FfxGame.Battle.cs:68-71`).**
   - `spoil_gear::read` allocated a `Vec<SpoilGear>` on every game update while results were open, and `newest_gear()` cloned it on every `ffxu_battle_end_gear` call. `ffxu_battle_end_gear` also copied `(n * 20).min(cap)` bytes when `cap` was not a multiple of 20 (writing partial trailing bytes), and `FfxGame.BattleEndGear(null)` threw `NullReferenceException`.
   - Fix: replaced `Vec<SpoilGear>` with fixed-capacity stack `SpoilGearList` (`[SpoilGear; 6]`), clamped copies to whole 20-byte records, guarded null buffers in C#, and added native unit tests for clamped counts, `0xff` ids, bad buffers, and `reset()`.

2. **Fixed (`1b733922`) — Results hover card stale on Gear Exchange swap or language change, and unclamped right edge (`unity/FFXUnity/Assets/FFXU/Runtime/UI/Battle/WonGearCard.cs:50-65`, `unity/FFXUnity/Assets/FFXU/Runtime/UI/BattleEndView.cs:68-71,564-605,848-856`).**
   - `SyncCard()` keyed rebuilds on a partial hash of `row`, `Id`, `Slots`, and `Ability0..3`, omitting `Name`, `Character`, `Armor`, `Formula`, `Power`, `Crit`, and language — so switching text language or swapping pieces in exchange (same `0x7000 + i` id) could leave stale text. Flipping the card right of the column also lacked right-edge clamping, and `Restart()` did not clear cached owner names.
   - Fix: added zero-alloc `WonGearCard.Same(in a, in b)` covering every field plus language/name/owner checks, clamped `x` inside screen bounds, reset card and owner-name cache in `Restart()`, and added EditMode tests in `ResultsGearCardTests.cs`.

3. **Fixed (`97f92630`) — `CountFollow` ×4 sample-window starvation and high-fps/high-S.Lv float stall (`unity/FFXUnity/Assets/FFXU/Runtime/UI/Battle/CountFollow.cs:27,37-90`).**
   - With `Samples = 8`, ×4 speed (120 updates/s) barely reached `MinSpan = 0.05 s` and dropped below it on jitter or multi-update frames (`Rate()` returned 0). Float accumulation could also stall on ULP rounding at very high frame rates (2000–4000 fps) and high S.Lv (50+).
   - Fix: widened ring buffer to 32 samples (covers full 0.25 s window at ×1/×2/×4), accumulated `_shown`/`_clock` in `double`, reset `_catch`/`_clock` in `Reset()`, and added EditMode tests in `ResultsCountFollowTests.cs` for ×1/×2/×4, 4000 fps at S.Lv 50+, backwards jumps, and 0 B/frame allocation.

4. **Fixed (`f2fa1909`) — Equipment 3D preview kept rendering behind covering menus and leaked stage hooks on teardown (`unity/FFXUnity/Assets/FFXU/Runtime/UI/FieldMenu/EquipmentPage.cs:475-506,585-589`, `unity/FFXUnity/Assets/FFXU/Runtime/UI/FieldMenu/EquipmentPreview.cs:74-90`, `unity/FFXUnity/Assets/FFXU/Runtime/UI/FieldMenuView.cs:116-121`, `unity/FFXUnity/Assets/FFXU/Runtime/UI/Battle/SpoilsModelStage.cs:113`).**
   - `EquipmentPage.PumpCore` called `TickPreview()` before checking `menuOpen && !effectiveBlocked`, so the 3D stage kept drawing behind Esc/Pause, Settings, Save/Load, RoomMap, F12, and PartyPicker. `EquipmentPage`/`EquipmentPreview` also did not dispose their `SpoilsModelStage`, leaving `RenderPipelineManager.beginContextRendering` and `Application.quitting` subscribed after `FieldMenuView.Dispose()`.
   - Fix: gated `TickPreview()` on `menuOpen && !effectiveBlocked` (calling `EquipmentPreview.Pause()` otherwise), released on staged hide, wired `IDisposable` into `FieldMenuView.Dispose()`, and added EditMode tests in `EquipmentPageTests.cs` for 20 open/close cycles, pause when blocked, and independent results/equipment stages.

5. **Fixed (`3ad4f95a`) — `ObjectDisposedException` on player shutdown (`unity/FFXUnity/Assets/FFXU/Runtime/UI/Battle/SpoilsModelStage.cs:97,302-306,621-665`).**
   - Exposed by live x-boss shutdown logs: `Application.quitting` disposed `SpoilsModelStage._cancel` before `Ui.OnDestroy` disposed `FieldMenuView`/`EquipmentPage`, causing `Release()` to call `_cancel.Cancel()` on a disposed `CancellationTokenSource`.
   - Fix: set `_cancel = null` when `Release()` runs after `_disposed`, guarded `AdvanceLoads`, and added a shutdown-order EditMode regression test. Live x-boss logs dropped from 1 exception to 0.

6. **Verified (no change needed).**
   - **Record layout:** exact 20-byte little-endian match across `ffx_unity_battle.h`, `spoil_gear.rs`, and `WonGearCard.cs`; read-only `Overlay` + `is_mapped` checks; `catch_unwind` across FFI; nothing read outside battle end (`0x20000` mask); key items stay in `e.Items` (never in gear spoils).
   - **Abilities size (`AbilitiesPage.cs`, `ffxu-abilities.uss`), wheel on sliders (`PcMenuAudioRow.cs`), Settings tab memory (`OptionsPanel.cs`, `UserSettings.cs`):** all verified, IL2CPP-safe, no reflection on hot paths, out-of-range/corrupt saved `SettingsPage` falls back safely to 0.

## Checks (at `3ad4f95a`)

| Check | Result |
|---|---|
| `tools/native.sh clippy` | exit 0, 0 warnings |
| `tools/native.sh test` | 440 passed (431 unit + 9 integration), 0 failed, 3 ignored, 0 game-gated skipped |
| `tools/native.sh build linux && install-unity linux` | built & installed; `nm -D`: `0000000000a9e950 T ffxu_battle_end_gear` |
| `tools/unity.sh check` | `FFXU compile ok` |
| `tools/unity.sh test EditMode "FieldMenu\|Abilities\|Options\|Settings\|Results\|Spoils\|Equipment\|GearCompare\|PcMenu"` | 272/272 passed, 0 failed |
| `tools/unity.sh build linux64` | `Succeeded (0 errors)`; player plugin exports `T ffxu_battle_end_gear` |
| Live x-boss: `--selftest-drops-3d --devsave=79 --battle=17,0,1 --drops-3d-shots=review-card` | `PASS` (firstOpen 9.009 ms, `card row 0: owner 'ぅずさてつ', card 'アイスブランド\|Weapon · for ぅずさてつ\|Power 16 · Crit +3%\|\|氷攻撃\|\|\|'`, `close cleanup verified (rt=False, inst=0)`, **0 exceptions/errors**; `20261210-013121-607449.log`) |
| Live x-boss: `--selftest-equipment-page --devsave=52` | `PASS` (weapon `w042` and armour `w088` `ready=True`, `inside=True`, `lowerRight=True` in both Remastered and Classic looks, **0 exceptions/errors**; `20261210-013206-628842.log`) |
| `tools/xleft.sh sweep 7 15 27` (x-left) | 3/3 PASS, 3/3 exact map/update matches, median / worst mean RGB diff 6.897 / 9.288 (0–255) |
| `python3 -I tools/check-privacy.py` | clean |

## Owner check

1. **Abilities:** open Triangle › Abilities on a member with no abilities and switch to one with abilities — the panel stays the exact same size.
2. **Wheel on sliders:** open Settings › Audio and scroll the mouse wheel over any volume slider — wheel up raises volume by 5 % (same as Right arrow, unmuting if muted) without scrolling the page underneath.
3. **Settings page memory:** leave Settings on e.g. Game or Audio, close it, reopen from Esc or the title screen, and restart the game — it reopens on that same page.
4. **Battle results fill:** win a battle at ×2 or ×4 — AP/gil amounts and S.Lv bars rise smoothly without stepping/stalling.
5. **Battle results hover card:** hover any won weapon or armour on the results screen (or select in Gear Exchange) — its owner appears beside its name in the list, and the hover card shows kind, owner, Power/Crit (or unusual formula) and ability slots/names; card hides cleanly when results close.
6. **Equipment 3D preview:** browse weapons and armour on Triangle › Equipment in both Remastered and Classic looks — the highlighted piece turns smoothly in the lower-right tile and pauses cleanly behind Esc/overlays.

## Follow-ups

- Non-blocking (noted in lane's `REPORT.md`): ~25 KB/frame of GC during battle results comes from outside `BattleEndView` (LateUpdate scripts / SRP) and belongs in a separate backlog item.
- Non-blocking: `EquipmentPreview` reuses `SpoilsModelStage`'s 6-slot (3×2) MSAA atlas while using only slot 0 (~1.6 MB transient while Equipment is open, released on close); a single-slot option on `SpoilsModelStage` could cut that 6× if desired later.
