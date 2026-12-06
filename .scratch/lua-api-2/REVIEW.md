review lua-api-2: land with follow-ups
282a563c

Independent review of lane B91 `lua-api-2` from starting head `0810a177` (code `bad7e2d6`), after merging `ffxu-dev` (`7e2f3fd7` -> `d957a19f`), through 6 review fix commits ending at `282a563c`.

## Findings and fixes

1. **Sandbox/budget bypasses via `FreeSteps`, `coroutine.resume`, and uncounted UI calls (High). Fixed: `10f4eaa6`.**
   - `ModBudget.cs`, `ModHost.cs`, `ModHost.Api2.cs`, MoonSharp (`Processor_InstructionLoop.cs`, `LuaBase.cs`, `CoroutineModule.cs`): `FreeSteps` (20,000 VM steps) allowed a mod to run expensive native calls (`string.gsub`/`rep`/`format`, `..` concats, `table.concat`/`sort`/`unpack`, `ffxu.ui.window`) past its time deadline while executing few bytecode instructions. Also, `coroutine.resume` caught `ScriptRuntimeException` with `Uncatchable == true`, allowing a coroutine to swallow UI/time/depth budget stops; API 2 `panel`/`hide_panel`/`toast` did not count toward `UiCallsPerFrame` (300); and `show` tables were not length-capped.
   - Fix: added `ModBudget.Charge(long)` (counted in `Steps` while keeping host-pause tolerance), charged native string/table/UI loops (zero-alloc direct `ClrCallback` wrapper `GuardStringWork`) and large MoonSharp concats/buffers, propagated `ex.Uncatchable` out of `coroutine.resume`, enforced `UiCallsPerFrame` on API 2 `panel`/`hide_panel`/`toast` and verified the cap in `Invoke`, and capped `show` table scans to 16 entries. Documented MoonSharp patches in `Assets/Plugins/MoonSharp/README.md` and `THIRD-PARTY-NOTICES.md`. Added `SlowNativeCallsCannotHideUnderFreeSteps` and coroutine/toast flood checks.

2. **PNG decompression bombs and unhardened `ffxu.store` JSON loading (High). Fixed: `aeed9695`.**
   - `ModHost.Api2.cs`, `ModWindows.cs`: `ImagePath` checked realpath containment and <= 1 MiB file size, but did not validate the PNG header or image dimensions before `ImageConversion.LoadImage`, allowing a small crafted PNG (e.g., 4096×4096 solid) to allocate tens of MiB on upload or non-PNG bytes to reach `LoadImage`. `ReadJson`/`ReadStoreFile` did not enforce `StoreEntries` (4096) / `StoreBytes` (64 KiB) / `StoreDepth` (8) when loading disk files, accepted trailing garbage and `NaN`/`Infinity`, dropped standard JSON escapes (`\n`,`\r`,`\t`,`\b`,`\f`,`\/`), and left stale disk data reusable if `KeepStore`'s `ToTree` failed on reload.
   - Fix: added `ModHost.CheckPngHeader` (8-byte PNG signature, `IHDR` length 13, width/height `1..1024 px`) checked in `ImagePath` and again in `ModWindows.Picture` before `LoadImage`; hardened JSON reader/writer limits, escapes, finite-number validation, and empty-store fallback in `KeepStore`. Expanded `AnImageMustStayInsideTheModsFolder` and added `TheStoreRefusesCyclesDeepNestingAndCorruptFiles`.

3. **Mod keys/clicks leaking to the game, invalid key names, and key-clash / `[keys]` override bugs (High). Fixed: `68b24986`.**
   - `FfxuKeys.cs`, `ModKeys.cs`, `GameInput.cs`, `ModWindows.cs`, `ModRuntime.cs`, `ModHost.cs`: `FfxuKeys.Withheld` did not include mod-bound keys so pressing a mod hotkey reached `GameInput` and cancelled ClickToMove; clicking an interactive mod window passed the click through to `game.MouseInput`; `ModKeys.Parse` accepted `"IMESelected"`, `"OEM1"`–`"OEM5"`, and `"10"` via raw `Enum.TryParse`; `FfxuKeys.Reset` / `DropConflicts` did not drop newly conflicting mod keys; `BoundKeys()` lacked `FfxuKeys.IsKeyBlocked` + bounds checks; and a partial `settings.toml [keys]` table replaced the entire `mod.toml [settings.keys]` table instead of merging keys.
   - Fix: added O(1) zero-alloc `ModKeys.IsBound(Key)` into `FfxuKeys.Withheld`, `ModKeys.DropConflicts(prefs)` on FFXU rebind/reset, tightened `ModKeys.Parse` (`char.IsLetter` + `ScanCode.Of != null`), tracked `ModKeys.PointerOverWindow` to withhold game mouse clicks over interactive mod windows, guarded `BoundKeys()`, and deep-merged `settings.toml` tables over `mod.toml [settings]`. Expanded key tests in `ModdingTests.cs`.

4. **API 1 surface leak (`enemies`, `battle_end` result arg) and per-call UI allocations (Medium). Fixed: `1c2b7a82`.**
   - `ModHost.Api2.cs`, `ModHost.cs`, `ModState.cs`, `docs/modding.md`: `ffxu.state.enemies` and the 2nd `result` argument to `battle_end` were exposed to API 1 mods contrary to `REPORT.md`; `SetItem`/`ReadItem` allocated per call (`string[]` for alignment names, boxed `Where`, eager error string formatting) and rejected `ClrFunction` callbacks; `RoomCode` and `ModBattler.Same` used reference equality.
   - Fix: restricted `enemies` and `battle_end`'s 2nd arg to API 2; eliminated per-call allocations in `SetItem`/`ReadItem` (verified 0 B with `Allocations.None` in `OnlyChangedElementsAreMarked`), accepted `ClrFunction` callbacks, fixed value equality on `RoomCode`/`ModBattler.Same`, and updated `docs/modding.md` (including listing `samples/mods/widgets`).

5. **`menu_open`/`menu_close` missed PC menu while paused, `BattleOutcome` flee misclassification, and damage/window edge cases (Medium). Fixed: `e9729d11`.**
   - `ModRuntime.cs`, `ModState.cs`, `ModWindows.cs`: `Menu` transitions were only checked inside `if (newUpdate)`, so opening/closing the PC menu (which holds `HoldPause` and pauses `s.Update`) never raised `menu_open("pc")` / `menu_close("pc")` or hid API 1 panels, and `SphereGrid.Open` was omitted from `"main"`. `BattleOutcome` misreported `"lost"` instead of `"fled"` when escaping allies left the battler list before enemies and let `_partyDown` beat `_results`. Damage dedup dropped duplicate simultaneous hits, missed pops at ×4/×8 speed, and reported `-1` for word-only pops (e.g. overkill). `Screen2` called `ActorOf` without `HasHead` (B92 multi-part bosses); Sensor reveal omitted `ScanOpen`/`!TargetHidden`; `MapName` updated after `RoomEnter`; `TurnOff()`/`OnDestroy()`/`ReloadAll()` left stale API 2 state/subscriptions; `Follow` skipped `x==0`/`y==0` after `Auto`; `Button` did not reset `borderLeftColor` when `Color == 0`.
   - Fix: extracted `ModMenuTracker` (ticked every frame) and `ModDamageTracker`, fixed `BattleOutcome` (`_partySeen`, `_results` precedence), guarded `HasHead`/`ScanOpen`/`!TargetHidden`, refreshed `MapName` before `MapLoaded`/`RoomEnter`, cleaned up lifecycle hooks, and fixed `Follow` + `Button` color reset. Added `MenuTrackerFiresOpenAndCloseForPcEscAndMain`, `DamageTrackerSpotsDuplicateHitsAndHighSpeedNumbers`, and flee/results tests.

6. **Bundled `encounters` mod under-counted battle gil (Medium). Fixed: `282a563c`.**
   - `Assets/StreamingAssets/mods/encounters/main.lua`: spotted in `field-after-battle.png` — party gil increased `665 -> 670` (+5 gil), while the counter showed `Gil from battles 1` because FFX's results screen increments `Save.Gil` across multiple ticks and the mod cleared `gil_at_start` on the first +1 rise.
   - Fix: accumulate the full post-victory gil ramp until 1 s of game time without a rise (or `room_enter`, `item_got("gil")`, or Reset), ignoring gil gains after fled/lost battles; also include `b.name` in enemy HP bar keys. Added `BundledEncountersCountsMultiTickBattleGilAndIgnoresFledChestGil`.

## Verified checks (at `282a563c`)

- **Compile**: `tools/unity.sh check` -> `FFXU compile ok`.
- **EditMode (filtered `ModdingTests|FfxuKeysTests|PcMenuTests`)**: 120/120 passed, 0 failed (`ModdingTests` 75/75 at `282a563c`).
- **EditMode (full suite, `282a563c`)**: 1653 total, 1646 passed, 0 failed, 7 skipped (9.77 s).
- **Linux player build (`282a563c`)**: `tools/unity.sh build linux64` -> `Succeeded (0 errors)`; `StreamingAssets/mods/encounters/main.lua` verified byte-identical in the built player.
- **Privacy**: `python3 -I tools/check-privacy.py` -> `privacy: clean`.
- **IL2CPP audit**: no `dynamic`, `System.Reflection.Emit`, `Activator`, or `MakeGeneric`; `Assets/link.xml` preserves `FFXU.Modding`, `FFXU.Runtime`, `MoonSharp.Interpreter`; only P/Invoke is B62's existing `libc` `realpath`/`free`.
- **x-boss hidden Run A (`--battle=3,0,0`, `282a563c`)**: `PASS` — `panel over updates 39-41, edit shown in 0.27 s, battle toasts 'Battle 1 starts (party HP 1138/1138)' / 'Battle 1 over in 14.8 s (party HP 1138/1138)'; clicks reach Lua, H hides/shows the counter, live edit reloaded in 0.52 s with the store kept; battle: window hp0, 3 turn and 5 damage events, counter Battles 1, Won / fled / lost 1 / 0 / 0, Gil from battles 5, Last won in 15 s`. Visually verified `field-after-battle.png` shows `Gil 670` / `Gil from battles 5`.
- **x-boss hidden Run B (`--battle=8,0,4 --mods-battle-stay=25`, `282a563c`)**: `PASS` — `clicks reach Lua, H hides/shows the counter, live edit reloaded in 0.26 s with the store kept; in battle for 25 s: window hp0 followed its battler, 1 turn and 0 damage events`.
- **Sweep (`tools/xleft.sh sweep 7 15 27`, mods off, same C# runtime)**: `3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: 6.896 / 9.208` (save 7: `9.208`, save 15: `6.896`, save 27: `6.667`).
- **x-left `--exclusive` Run A + `--mods-cost=10` (`282a563c`, 1861×1024 Vulkan, Besaid beach, 4 mods on: `battle-log`, `encounters`, `hello-ffxu`, `widgets`)**: `PASS` (`Gil from battles 5`, `damage 0 (overkill) to 20`, live edit reloaded in 0.50 s with store kept).
  - `GPU during the run: others 0.5% on average, 1.3% at most (23:09:42 gnome-shell:1.3), over 34 samples; GPU busy 51% on average; shader clock 800-1905 MHz, memory clock 100-875 MHz; box CPU busy 23% on average, 31% at most`
  - Work times, mean / p95 / p99 in ms (300 game updates, 2784–2894 frames per window, 0 B mods alloc on all 4 windows):

| Window | mods | mainWork | render | gpu | gap (beside it) |
| --- | --- | --- | --- | --- | --- |
| off-1 | 0.001 / 0.001 / 0.001 | 2.232 / 4.617 / 5.136 | 0.817 / 1.130 / 1.231 | 2.340 / 2.925 / 2.938 | 3.457 / 5.315 / 5.807 |
| on-1 | 0.051 / 0.382 / 0.443 | 2.321 / 5.300 / 5.743 | 0.835 / 1.152 / 1.243 | 2.377 / 2.976 / 2.990 | 3.540 / 5.948 / 6.420 |
| off-2 | 0.001 / 0.001 / 0.001 | 2.228 / 4.638 / 5.099 | 0.824 / 1.145 / 1.233 | 2.347 / 2.931 / 2.942 | 3.469 / 5.290 / 5.771 |
| on-2 | 0.052 / 0.383 / 0.447 | 2.322 / 5.258 / 5.850 | 0.862 / 1.158 / 1.250 | 2.406 / 2.977 / 2.987 | 3.592 / 5.990 / 6.536 |

  - Mods delta: `+0.051 ms` mean (`0.382–0.383 ms` p95 on the 30 Hz update frames), `0 B` allocated; `mainWork` `+0.09 ms`, `render` `+0.02–0.04 ms`, `gpu` `+0.04–0.06 ms`.

## Follow-ups (non-blocking)

1. **`ModWindows._images` texture lifetime (`unity/FFXUnity/Assets/FFXU/Runtime/Modding/ModWindows.cs:43,411-421,520`)**: cached `Texture2D`s are evicted when the same path's mtime changes or on `ModWindows.Dispose()`, not when a mod is unloaded/disabled or switches away from an image path. Evict unreferenced textures on mod unload/window rebuild if long sessions churn mod images.
2. **`ModHost.ReadWindow` partial mutation on error (`unity/FFXUnity/Assets/FFXU/Runtime/Modding/ModHost.Api2.cs:141,162`)**: updating an existing `ModWindow` mutates `w` in-place while parsing items, so a `pcall`-caught invalid item partway through leaves earlier fields/items modified. Stage parsed specs into a temporary or rollback on throw if transactional updates are desired.
3. **`FfxuKeys.ModConflict` vs `--bind=` CLI overrides (`unity/FFXUnity/Assets/FFXU/Runtime/FfxuKeys.cs:202`)**: conflict detection checks saved `UserSettings` (and game/modifier keys) rather than transient `--bind=` CLI overrides.
