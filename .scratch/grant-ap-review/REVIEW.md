land
reviewed head cb711db77

# grant-ap-spheres (d5e7662ac / 40e26bd23) — Independent Review (quick static pass)

Scoped per `.scratch/grant-ap-review/NOTE-quick.md`: static line-by-line review of points 1–4 (`git diff d5e7662ac^1 d5e7662ac`, 21 files), fixing real bugs with failing-first tests and running only the targeted tests for our fixes (release 182 runs the full native and EditMode suites; no live x-left runs or pictures).

## 1. Native `grant_item` and ABI

Reviewed `native/ffx-unity-core/src/cheats.rs`, `native/ffx-unity-core/src/abi/cheats.rs`, `native/include/ffx_unity_cheats.h`, `unity/FFXUnity/Assets/FFXU/Interop/FfxGame.Cheats.cs`, and upstream `MsSaveItemUse` (`upstream/ffx-rust/crates/ffx-battle/src/save.rs`).

- **Bounds & save safety:** `check_item_request` enforces batch size `1..=16`, item IDs `0x2000..=0x206f` (matching FFX's `0x70` = 112 standard inventory items / `MsDebugFullItem`), and amounts `1..=99` (rejecting 0, >99, negative-as-`u32`, key items `0xa000+`, equipment `0x5000+`). `MsSaveItemUse` clamps stacks to `0..=99`, places absent items in the first free slot (`0..0x70`), sets the `ITEM_CHECK` bit (within the 256-bit table), rebuilds `ITEM_WINDOW`/`ITEM_WINDOW2`, and returns `-1` cleanly when all 112 slots are occupied without corrupting save data.
- **Thread & timing:** Runs on the game thread at the frame boundary (`enqueue_boundary_job` -> `run_frame_jobs`) behind `gate_items`. Refuses title/opening/attract/unloaded (`map` 0, 23, 0x15c, 0x15d), battle/battle_pending, game menus (`MENU_ACTIVE_MASK`/`MENU_RESERVE`), sphere grid (`SPHERE_GRID_RUNNING`), save screen/write/Al Bhed merge, and room jumps (`JUMP_REQUEST`). **Bug found and fixed (`8ae21758b`):** `SAVE_MACHINE_STATE` omitted active load states `0xb..=0x11` of `SaveDataMachine_Update`.
- **ABI agreement:** `ffxu_grant_items` and `ffxu_grant_items_result` match across `ffx_unity_cheats.h`, `abi/cheats.rs`, and `FfxGame.Cheats.cs` (cdecl, types, null pointer and length guards before `from_raw_parts`, `-2`/`-1`/`len` status protocol).

## 2. Lua API 16 and sandboxing

Reviewed `ModHost.Api16.cs`, `ModHost.Api12.cs`, `ModManifest.cs`, `ModRuntime.cs`, `docs/modding.md`, and `ModdingApi16Tests.cs`.

- **Permissions & isolation:** `ffxu.cheats.grant_item` goes through `CheatGate(m)` (requiring both `cheats = true` in `mod.toml` and Settings › Mods › "Allow cheat mods"), shares `MaxPendingGrants` (8) with `grant_ap`, and emits one log line and one toast per refusal/completion. API 1–15 mods do not see `ffxu.menu.section`, `ffxu.menu.row`, `ffxu.cheats.grant_item`, or the table form of `ffxu.menu.action`.
- **Sandboxing, budgets, read-only, reload:** `Api16Menu` and `Api16Cheats` populate `menu`/`cheats` before `ReadOnly(...)` wraps them. `MenuSection`, `MenuRow`, and `ParseItemGrantArgs` reject invalid types/ranges/duplicates and use MoonSharp raw table lookups (`Table.Get`), preventing metamethod abuse. `RunActionButton` and `AnsweredItems` run under `EventBudgetMs`; `StopApi12` clears `MenuSections` and `MenuActions` and nulls `Done` on pending grants on stop/reload.
- **Docs & API bump:** `ModManifest.CurrentApi = 16` and `docs/modding.md` (`ffxu.api`, API 16 section/row/action/remove/grant_item tables, limits, and `grant-ap` notes) match the implementation.
- **Bug found and fixed (`c013151e8`):** `RunAction`, `RunActionButton`, `Answered`, and `AnsweredItems` did not call `PushState(m)` before invoking Lua handlers, leaving `ffxu.state` stale for mods without an `update` handler (including `grant-ap`).

## 3. `ModActionsView` and `ModActions`

Reviewed `ModActionsView.cs`, `ModActions.cs`, `PauseView.cs`, `pc-menu.uss`, and `ModActionsViewTests.cs`.

- **Sections, button rows, filter & layout:** Collapsible sections persist per-session state in `_collapsed`, clamp `_cursor` and `_buttonCursor` cleanly across rebuilds/collapses, skip empty sections, and surface orphaned actions as unsectioned rows. `ModActions.FilterItems` searches mod name/id, section label, action label/description, and button label/description (including collapsed sections) and flattens matching buttons into directly runnable filter rows. `Tick()` does zero work while hidden and zero per-frame allocation when idle. `pc-menu.uss` uses `flex-wrap: wrap` on `.pc-mod-btn-row` and `.pc-mod-btn-line` so narrow 4:3 layouts wrap cleanly without clipping (same PC menu theme across both looks).
- **Bug found and fixed (`cb711db77`):** Clicking an inline button or section header/row while the filter box had focus did not blur the filter (rich elements have `focusable = false`), trapping keyboard navigation in the filter; hiding the filter when `ModActions.Count <= FilterAt` also left `_filter` focusable and `_focusFrom` armed.

## 4. Bundled `grant-ap` mod

Reviewed `StreamingAssets/mods/grant-ap/mod.toml` and `main.lua`:
- `enabled = false`, `cheats = true`, `api = 16`: off by default, nothing runs until explicitly enabled.
- Registers 3 sections (`party-ap`, `spheres`, `members` collapsed by default) and 9 inline button rows; only subscribes to `map_loaded` to refresh renamed character labels (no per-frame work). Nothing is granted on load or map change; every grant requires a button press.

## 5. Findings and fixes

1. **`8ae21758b` — Native gate allowed AP/item grants during active save load (`native/ffx-unity-core/src/cheats.rs`):** Added `0xb..=0x11` (`SaveDataMachine_Update` active load states; `0xa` stays allowed as idle-after-load) to `SAVE_MACHINE_STATE` in `gate_inner`, plus failing-first load-state assertions and explicit key-item (`0xa000`), equipment (`0x5000`), and negative-as-`u32` (`u32::MAX`) bound checks.
2. **`c013151e8` — Stale `ffxu.state` in `RunAction`, `RunActionButton`, and cheat callbacks (`ModHost.Api12.cs`, `ModHost.Api16.cs`, `ModdingApi16Tests.cs`):** Called `PushState(m)` before `Invoke` in `RunAction`, `RunActionButton`, `Answered`, and `AnsweredItems` (matching `Fire` and API 2/14 UI callbacks). Without this, mods without an `update` handler (including `grant-ap`) saw stale `ffxu.state.battle == false` during battle, bypassing `grant-ap`'s synchronous in-battle refusal while the Esc menu pauses the game. Failing-first test: `ModdingTests.Api16RunActionAndButtonPushFreshStateBeforeInvoking`.
3. **`cb711db77` — Stuck filter focus on rich-row clicks and filter hide (`ModActionsView.cs`, `ModActionsViewTests.cs`):** Called `BlurFilter()` on `Select(..., confirm: true)`, inline button clicks (unified via `ClickInlineButton`), and when `Rebuild` hides the filter (`!filterWanted`). Failing-first test: `ModActionsViewTests.FilterFocusReleasesOnRichClickAndWhenFilterHides`.
4. **Already fixed on `ffxu-dev` (`14aa20af6`) — Unwarmed `'▾'` glyph in `ModActionsView.cs:447`:** Release 182's EditMode suite caught `UiWarmGlyphsTests` failing on `'▾'` used by expanded section headers; fixed on `ffxu-dev` in `14aa20af6` (added to `PauseView.FallbackGlyphs`), not redone here.

## 6. Checks

- Failing-first native test before `8ae21758b`: `tools/native.sh test linux -p ffx-unity-core --lib cheats` -> **12 passed, 1 failed** (`the_gate_refuses_the_save_screen_and_a_save_being_written` panicked on load state `0xb` returning `None`).
- Passing native test after `8ae21758b`: `tools/native.sh test linux -p ffx-unity-core --lib cheats` -> **13 passed, 0 failed** (`0 game-gated tests skipped`).
- Failing-first EditMode tests before `c013151e8` / `cb711db77`: `tools/unity.sh test EditMode "Api16RunActionAndButtonPushFreshStateBeforeInvoking|FilterFocusReleasesOnRichClickAndWhenFilterHides"` -> **0 passed, 2 failed** (stale `plain:false:66` / `btn:false:66`, and `FilterHasKeys` remained `True` after clicking an inline button).
- Passing EditMode tests after `c013151e8` / `cb711db77`: `tools/unity.sh test EditMode "Api16|BundledGrantAp|ModActionsViewTests"` -> **26 passed, 0 failed, 0 skipped**.
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- Full native suite, clippy, full EditMode, and live x-left runs: **not run** per `.scratch/grant-ap-review/NOTE-quick.md` (release 182 runs full native + EditMode; no boxes used or dirtied).
- `.scratch/` leftovers: only `.scratch/grant-ap-review/{REVIEW-PROMPT.md,NOTE-quick.md,REVIEW.md}`; temporary `.scratch/unity-EditMode.*.xml` files deleted.

## 7. Pictures

Not run (per `.scratch/grant-ap-review/NOTE-quick.md`).

## 8. Follow-ups

None.

## 9. Owner check

try in next build: enable Grant AP & Spheres and Allow cheat mods in Settings › Mods, open Esc › Mods › Grant AP & Spheres, verify collapsible sections (Party AP, Spheres +99, collapsed Party Members), Left/Right button stepping and Enter/click grants, verify clicking a button after focusing the filter box returns arrow keys to the list, and verify pressing a grant button during battle refuses immediately with the battle toast.
