land with follow-ups
reviewed head e82f261e7

# Review of B301 `cloister-shiva`

Reviewed branch `lane/cloister-shiva` at `e82f261e7` (code commits `a5c62c8c8` and `d3ad0766b`, report `2ef403b80`, base `22e02489c`; verified clean merge-tree against latest `ffxu-dev` `0a551fc80` with zero overlapping files). No code fixes were required; both root causes of owner report `2026-12-14_0045_mcyt05` (`room=239`, `story=1550`, `World.Battle=False`, `PlayerControl=True`, `Menus.BattleWindow=1`) are fixed cleanly for the full class across all six cloisters.

## Findings

1. **Stale `Menus.BattleWindow` audit (complete across `Runtime/` and native):**
   - `CutsceneSkip.HasBlockingMenu` (`unity/FFXUnity/Assets/FFXU/Runtime/UI/CutsceneSkip.cs:195`) now gates `m.BattleWindow != 0` on `s.World.Battle`, and `CloisterView.Tick` (`CloisterView.cs:411`) routes through the extracted `CloisterRules.IsOfferUiBlocked` (`CloisterRules.cs:69-73`).
   - Audited every remaining reader of `Menus.BattleWindow` across `unity/FFXUnity/Assets/FFXU/Runtime/` (and `0a551fc80`'s added `CaptureHelperSelfTest.cs`) and `native/ffx-unity-core/src/`:
     - `BattleMenuView.cs:327` — gated on `s.World.Battle && !m.EscMenu && !m.BattleEnd.Open`.
     - `BattleHudView.cs:126` — gated on `s.World.Battle && !s.Menus.BattleEnd.Open && !s.Menus.EscMenu`.
     - `BattleWinShortcut.cs:100` — gated by `if (!s.World.Battle) return;` (`:52`).
     - `ModRuntime.cs:568` — gated by `if (!s.World.Battle) { ... return; }` (`:515`).
     - `RagdollDirector.cs:1408` — only called from `Before()` which returns at `:318` when `!s.World.Battle`.
     - `BugReports.cs:750` — `BattleText(s)` only called when `w.Battle` is true (`:582`).
     - `native/ffx-unity-core/src/minigame.rs:608` — gated on `if i.in_battle` (`:178`).
     - Self-tests (`EnemyEditorSelfTest`, `FoliageSelfTest`, `TorchBobSelfTest`, `ShatterSelfTest`, `BattleInfoSelfTest`, `CaptureHelperSelfTest`, `BattleUiSelfTest`, `OverdriveSelfTest`, `PortraitSelfTest`, `ReviveTargetSelfTest`, `SensorSelfTest`, etc.) all read it inside battle phases only.
     - Note: `REPORT.md` cited 3 of the 6 other production readers; all 6 plus native were verified gated. No remaining reader trusts `BattleWindow` outside battle.
   - **Battle-start & battle-end frames (verified against `upstream/ffx-rust`):**
     - `World.Battle` reads `m.u8(BTL_STATUS) != 0` (`ffx-state/src/read.rs:835`).
     - At battle start, `BTL_STATUS` (`0x0112_a8e0`) transitions `0 -> 6/8/9/10..0x16 -> 1` through load and opening (`ffx-battle/src/read.rs`), so `World.Battle == true` blocks `CutsceneSkip` (`CanStartInEngine`/`Tick`), and native `cloister.rs` `safe_now()` also checks `battle == 0 && battle_pending == 0`.
     - At battle end, `BTL_STATUS` stays non-zero (`2`, `0x17..0x21`) until `ffx-battle/src/free.rs:509` clears it. When Battle Results (`Menus.BattleEnd.Open`) remain visible on the field, `ffx-state/src/read.rs:1301` sets `BattleEnd.Open` iff `(MENU_MAIN_MASK & 0x2_0000) != 0` (bit 17), which is outside `CutsceneSkip`'s allowed tutorial mask (`0x16`, `0x13`, `7`, `9`, `0x15`), so `(m.MainMask & ~allowed) != 0` in `HasBlockingMenu` stays true while results show. Neither cutscene skip nor cloister offer can activate while a battle opens or its results show.

2. **Macalania story window (`1542..1557`), `w44 e4` exit, and the other five cloisters (verified against shipped script disassemblies):**
   - `mcyt0500` (room `239`): way-in sets `story = 1530` (room laid out solved); after Seymour before Shiva is `1540`. With `unsolved_from = 1542`, neither offers.
   - After Shiva (`mcyt0600`), `story = 1545`. Crossing `z = 52` runs `mcyt0500 w35 e4` (`!v101 && 1542 <= v0 < 1550`), shattering the ice bridge and writing `story = 1550` — the **start** of the puzzle, not completion. Solving writes `save+0x486 = 1` (`v4`, read only inside `mcyt0500` and never referenced by any other Macalania script) without advancing `story`.
   - `mcyt0500 w44 e4` is an unconditional `Native_MapChange(106, 1)` into Great Hall (`mcyt0200`), keeping `story` at `1545` or `1550` (it does **not** write `1557` itself; doing so would skip the escape).
   - `mcyt0200 w35 e1` checks `1545 <= story <= 1552`, sets up the Guado guards and trigger `w47`; crossing `w47 e2` calls `mcyt0200 w35 e11`, which runs the escape cutscene, writes **`story = 1557`**, and jumps via `Native_MapJump(153, 1)` to road `153` (`mcyt0000`, which checks `1557 <= story <= 1580`).
   - Therefore: no offer at `1530`/`1540`, offers at both `1545` and `1550`, none at `>= 1557` (or `2970` revisit), and skipping via `[w44 e4]` lands cleanly in room `106` with the Great Hall escape intact and no skipped story step (matching Kilika `[w37 e4 -> 45]` and Bevelle `[w56 e4 -> 226]`).
   - Verified the other five cloisters unchanged in `native/ffx-unity-core/src/cloister.rs` and `CloisterSites.cs` against their scripts: Besaid (`bsyt0100`, `0..164`, `w30 e5`), Kilika (`klyt1000`/`klyt1100`, `0..344`, `w37 e4`), Djose (`djyt0600`, `0..998`, `w6 e6` + `w66 e4`), Bevelle (`bvyt1100`/`bvyt1200`, `0..2145`, `w56 e4`), Zanarkand (`dome0700`, `0..2775`, `w39 e46` + `w33 e2`).

3. **Destruction Sphere prize (verified against VBF `takara.bin`, `item.bin`, `mcyt0500.ebp`, and disassembly):**
   - `mcyt0500 w19 e2`: entry PC `0xd13b` (`y < 75` floor-height guard) jumps to `0xd159` — exact match with `entry_pc_override: Some((0xd13b, 0xd159))`.
   - Chest body sets `save+0xc5c |= 0x08` (Macalania Anima bit), calls `GiveEventReward(1, 485)` (`takara #485`: `kind=2`, `qty=1`, `item_id=0x205e` = **Luck Sphere**), disables the chest trigger (`op_79`), and writes `save+0x480 = 1` (per-room opened flag).
   - `w19 e0` checks `save+0x480 == 1` on room load to keep the chest open and non-interactive (preventing in-game double-pickup), and `cloister.rs` `read_live` checks `anima_open && room_open` (`save+0xc5c & 0x08` and `save+0x480 & 0x01`), greying Choice 1 and rejecting `Action::Chest` in `action_is_safe` (preventing skip double-pickup).

4. **`CloisterSelfTest.cs` changes (`+168` lines):**
   - Gated on `GameSettings.Arg("selftest-cloister") == null` in `Install()` (`CloisterSelfTest.cs:70`); zero overhead or behaviour change on normal runs.
   - Bounded by `TimeoutSeconds()` (default 150 s with walk / 90 s without, plus linger) and the 5 s game-update stall check in `LateUpdate()`.
   - Two minor non-blocking gaps recorded as follow-ups below: `Install()` does not check `BuildFlavor.IsDev` even though `--cloister-win-battle` invokes `RequestBattleWin()` (unlike `BattleWinShortcut.cs:28` / `StateOverlay.cs:236` / `ArenaSelfTest.cs`), and the post-walk settle loop (`CloisterSelfTest.cs:807-813`) handles `s.World.Battle` without invoking `winBattleOnMenu`/`BattleEnd.Open`.

5. **Pre-existing `--selftest-cloister-manual --devsave=7` failure (root cause found on `ffxu-dev`):**
   - Reproduced on `x-boss`: fails at Besaid Beach `field-ready` (`map=70`, before any cloister warp) on 4 hidden focusable controls: `FFXU game UI:ScrollerSlider#unity-slider` + `VisualElement#` (×2).
   - **Cause (pre-existing on `ffxu-dev`, commit `64f83d56c`, verified still present at `0a551fc80`):** `unity/FFXUnity/Assets/FFXU/Runtime/UI/FieldMenu/StatusPage.cs:170` creates `var colRightScroll = new ScrollView(ScrollViewMode.Vertical) { name = "status-col-right" };` without calling `FfxuKeys.DisableFocusRecursive(colRightScroll)`. Every `ScrollView` creates two scrollers (`horizontalScroller`, `verticalScroller`), each owning a focusable `ScrollerSlider#unity-slider` + inner `VisualElement` (4 controls total). Every other `ScrollView` in `FFXU game UI` (`AnywhereLoadView.cs:106`, `GameStoppedView.cs:415`, `CharacterRenameView.cs:89`, `NameEntryView.cs:128`, `OptionsPanel.cs:116`) calls `FfxuKeys.DisableFocusRecursive(...)`. Left untouched here (outside B301 scope).

6. **Tests & independent mutation proofs:**
   - **Native mutation:** changing `done_story: 1557 -> 1550` in `native/ffx-unity-core/src/cloister.rs` caused `tools/native.sh test linux -p ffx-unity-core --lib cloister` to fail (`rc=101`, 20 passed / 4 failed: `all_six_cloisters_entry_state_table`, `macalania_skips_from_both_1545_and_1550_via_great_hall_exit`, `macalania_way_in_is_not_unfinished_and_way_out_is`, `room_table_has_all_six_cloisters_and_exact_steps`); restored cleanly.
   - **C# mutation:** dropping `s.World.Battle &&` in `unity/FFXUnity/Assets/FFXU/Runtime/UI/CutsceneSkip.cs:195` caused `tools/unity.sh test EditMode "CloisterSkipTests|CutsceneSkipTests"` to fail (`rc=8`, 34 passed / 3 failed: `OfferFollowsLiveStateAcrossCutsceneNameEntryMenuAndF7`, `OfferShowsAfterBattleWithStaleBattleWindowAcrossAllSixCloisters`, `StaleBattleWindowOnFieldDoesNotBlockSkipOrMenus`); restored cleanly.

## Fixes

None needed; reviewed head `e82f261e7` passes all checks without code changes.

## Checks

- `tools/native.sh clippy`: **0 warnings**, exit 0.
- `tools/native.sh test`: **680 passed, 0 failed, 4 ignored, 0 game-gated skipped** (including 24/24 `cloister::tests`).
- `tools/native.sh build linux && tools/native.sh install-unity linux`: built and installed `libffx_unity_core.so` at `e82f261e7`.
- `tools/unity.sh check`: `FFXU compile ok`, exit 0.
- `tools/unity.sh test EditMode "Cloister|CutsceneSkip|TestHelper|BattleMenu|BattleHud"`: **53/53 passed**, 0 failed, 0 skipped.
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- **Sweep (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/cloister-shiva-review tools/xleft.sh sweep 7 15 27`):** **3/3 PASS**, 3 exact map/update matches, 3/3 within 12/255, median / worst mean RGB diff **`6.888 / 9.258`** (`7: 9.258`, `15: 6.888`, `27: 6.681`).
- **Live runs at `e82f261e7` (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/cloister-shiva-review`, both boxes cleaned with `clean --all` after):**
  - **`x-left` primary review run (`devsave 57` -> Seymour -> Shiva -> `239` `1545` -> `storypt:0;0;60` `1550` -> `prize` -> `106`, `--selftest-timeout=270`):** **PASS** (exit 0, 0 exceptions/errors): `ready in room=239 map=239 story=1550 trial=4(Macalania) unfinished=True chestBits=0x07 btlWin=1 rawPos=(0.0,0.2,-100.0) hasChest=True chestOpen=False`, `offer visible in Macalania room=239 story=1550 chestBits=0x07 btlWin=1 grey1=False`, `PASS: prize ok: room 239->106 story 1550->1550 bits 0x07->0x0f roomFlag=True fallback=False result='Prize taken: Luck Sphere · Trial skipped' speed=1.00; after linger: room 106 story 1550`, `items 39->40`.
    - Visually inspected fetched pictures in `.scratch/cloister-shiva/shots/review-1550/`:
      - `reach.png`: Tidus in Macalania Cloister (`mcyt05`) right after the ice bridge collapsed (`story 1550`, `btlWin=1`).
      - `panel.png`: "Cloister of Trials" offer panel cleanly displayed over the 3D room with `Skip it + Destruction Sphere` selectable (not greyed).
      - `end.png`: `Prize taken: Luck Sphere · Trial skipped` banner + `Luck Sphere` pickup toast on transition.
      - `linger-end.png`: landed at the top of Great Hall stairs (`mcyt02`, room `106`) with the Guado guards waiting below (escape scene intact).
  - **`x-boss` `devsave 57` -> Seymour -> Shiva -> `239` `1545` (`btlWin=1`) -> `prize` -> `106`:** **PASS** (`room 239->106 story 1545->1545 bits 0x07->0x0f roomFlag=True fallback=False items 39->40`).
  - **`x-boss` `devsave 57` way-in `1530` `none`:** **PASS** (`no offer shown in room 239 (story 1530, unfinished=False)`).
  - **`x-boss` `devsave 58` Macalania `1545` `skip` (no sphere):** **PASS** (`room 239->106 story 1545->1545 bits 0x07 fallback=False result='Trial skipped' items 39->39`).
  - **`x-boss` `devsave 18` Kilika `skip`:** **PASS** (`room 108->45 story 340->340 bits 0x01 fallback=False result='Trial skipped'`).
  - Visually inspected implementer's 6 pictures in `.scratch/cloister-shiva/shots/preseymour-{1545,1550}/{panel,end,linger-end}.png` as well; all clean.

## Follow-ups

1. **Pre-existing focus leak breaking `--selftest-cloister-manual --devsave=7`:** Add `FfxuKeys.DisableFocusRecursive(colRightScroll);` to `unity/FFXUnity/Assets/FFXU/Runtime/UI/FieldMenu/StatusPage.cs:170` (introduced in `64f83d56c` on `ffxu-dev`).
2. **Dev-build gate on `CloisterSelfTest` (and `CloisterManualSelfTest`):** Gate `CloisterSelfTest.Install()` (`CloisterSelfTest.cs:70`) on `if (!BuildFlavor.IsDev) return;` so release builds cannot activate `--selftest-cloister` / `--cloister-win-battle` (`RequestBattleWin()`), matching `BattleWinShortcut.cs:28` and `ArenaSelfTest.cs`.
3. **Minor `CloisterSelfTest.cs` settle-loop hardening:** Handle `winBattleOnMenu` / `s.Menus.BattleEnd.Open` inside the post-walk settle loop (`CloisterSelfTest.cs:807-813`) for parity with `:546-568` and `:706-723`, and add a small cooldown around `ui.NameEntry.SubmitForTest()` (`:541`, `:701`, `:802`).

## Owner-Check Text

- **Macalania Cloister skip after Seymour & Shiva (`2026-12-14_0045_mcyt05`):** Load a save before the Seymour fight in Macalania Temple, fight Seymour, name Shiva, and walk out into Macalania's Cloister of Trials. Confirm the "Cloister of Trials" skip prompt appears both right at the entrance (`story 1545`) and after walking onto the ice bridge so it shatters (`story 1550`). Choose "Skip it + Destruction Sphere" and verify you receive the Luck Sphere and land at the top of the Great Hall stairs with the Guado escape scene ready; also verify no prompt appears on the way *in* before Seymour.

## `.scratch/cloister-shiva/` Inventory

- `PROMPT.md`, `STATE.md`, `REPORT.md`, `REVIEW-PROMPT.md`, `REVIEW.md`
- `shots/preseymour-1545/{panel,end,linger-end}.png`
- `shots/preseymour-1550/{panel,end,linger-end}.png`
- `shots/review-1550/{reach,panel,end,linger-end}.png`
