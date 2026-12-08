ready f2124c2f

# B151 `items-page`: Triangle › Items (Full Page + Double-Back Diagnosis)

Branch `lane/items-page` at `f2124c2f` (branched from B150's page split `fb43b6ba`, merged `ffxu-dev` at `2f7e501f` and `f2124c2f`).

## 1. Double-Back Cause (Confirmed from Game State)

Confirmed in both `upstream/ffx-rust/crates/ffx-menu/src/item.rs` and live guest memory (`TkMenuCtrlItem` at `g_TkMenuSlots[3] + 0x1c`, live logs on saves 1/4/7/90):

1. Opening Triangle › Items (`MenuItem_Open_008c5f20`) creates the 4-entry top bar (`g_TkMenuSubCmdWindow`: **Use**, **Sort**, **Equipment**, **Key Items**) inactive, then advances `TkMenuCtrlItem` state `0 -> 1 -> 2 -> 3 -> 4 -> 6` (`ItemListUse`), placing focus directly inside the two-column inventory list (`g_TkMenuItemWindow`).
2. Pressing **Back** once in state `6` sets `g_TkMenuItemWindow + 0x45 = -1`, which transitions `ctrl_state` `6 -> 19 -> 20 -> 52 -> 53` (`sub_cmd_pick` — **Top Bar focus**, with `MENU_HELP_MESSAGE` switching to `"Use item."`). The page does **not** close yet; FFX always moves focus up to the top bar first so the player can switch to Sort, Equipment, or Key Items.
3. Pressing **Back** a second time in state `53` transitions `53 -> 54 -> 55 -> 56` (`MAIN_SLEEP_MENU(3); MAIN_ACTIVE_MENU(1, 0)`), closing Items back to the Triangle main menu.

**Why it looked broken:** The old `ItemsPage` stub only drew 11 rows of `Save.Items` and never drew the top bar, focus state, or help line—so the first Back silently moved the game's focus onto an invisible top bar.

**Fix (B29-compliant, matches FFX):** The top bar, focus indicator, help line, and contextual Back button are now drawn directly from the game's live state. Pressing Back once from the list visibly moves focus to the top bar (gold focus border, `▸ Use` arrow, `"Top bar focused · Back closes Items"` badge, help `"Use item."`, Back button switches from `"Top Bar"` to `"Close"`), and the second Back closes the page.

Live evidence (`20261208-195909-1146546.log`, `--devsave=7`):
- Open: `focus=ItemListUse ctrl=6 view=Items bar=0 cur=0 help='Restores 200 HP of one character.'`
- 1st Back: `1st Back -> Bar OK (ctrl=53, help='Use item.')`
- 2nd Back: `2nd Back -> closed to Triangle main menu OK (Back presses from list=2, from bar=1)`

Exact Back presses to close from every focus:
- **Top Bar (`ctrl=53`)**: 1 press
- **Use list (`ctrl=6`) / Key Items (`ctrl=45`) / Sort menu (`ctrl=14`)**: 2 presses
- **Target Select (`ctrl=11`) / Manual Item Sort no pick (`ctrl=23`) / Manual Gear Sort no pick (`ctrl=35`)**: 3 presses
- **Manual Sort with held pick (`pick_index >= 0`)**: 4 presses (cancel pick -> Sort menu -> Top Bar -> Close)

## 2. Game's Items State & Where It's Read

Read-only native observer in `native/ffx-unity-core/src/items.rs` + `native/ffx-unity-core/src/abi/items.rs` (`ffxu_items_state`, `native/include/ffx_unity_items.h`), producing the compact `"FXIT"` v1 binary payload (read once per update when Items is open; lock-free `AtomicBool` fast-path returns `0` immediately when closed):

- **Main menu slot & controller**: `g_TkMenuSlots[3]` (`0x008e_0be8`, bit 3 of `MainMask`), `TkMenuCtrlItem` (`0x008c_5450`) state `0..56` (`+0x1c`), `sub_cmd_idx` (`+0x28`), `sort_cmd_idx` (`+0x2c`), `use_item_slot` (`+0x30`), `use_item_id` (`+0x32`), `sort_from` (`+0x34`).
- **Sub-windows**:
  - Top bar `g_TkMenuSubCmdWindow` (`0x0143_a8a8`): cursor, 4 enabled flags (including Key Items disabled when `MENU_IMPORTANT_COUNTER == 0`).
  - Sort sub-menu `g_TkMenuSubCmdWindow2` (`0x0143_ad78`): cursor (`0 = Manual`, `1 = Auto`), open flag.
  - Item / Key-Item two-column lists `g_TkMenuItemWindow` (`0x0143_ac48`) & `g_TkMenuItemWindow2` (`0x0143_afa8`): `top_row`, `cursor_index`, `pick_index`, `count`, per-slot `(id, qty, usable_flag)` from `MENU_ITEM_LIST` (`0x0144_2908`, 112 slots) and `MENU_IMPORTANT_LIST` (`0x0159_6f70`) / `MENU_IMPORTANT_COUNTER` (`0x0186_a380`, fixed kernel slot layout).
  - Equipment sort list `g_TkMenuItemGearWindow` (`0x0143_ae80`): `top_row`, `cursor_index`, `pick_index`, `count`, reading each weapon/armour record via `ms_get_save_weapon` (`EQUIP_TABLE` `0x00d3_0f2c`), resolving owner, equipped flag, weapon vs armour icon kind, name id, and ability count.
  - Target select `g_TkMenuItemTargetWindow` (`0x0143_b100`): cursor, `all_targets` flag, `target_mask` (valid/invalid bitmask), row list of party members & aeons with live HP/maxHP, MP/maxMP, and KO status from `PLY_SAVE` (`0x00d3_2060`).
  - Live help line `MENU_HELP_MESSAGE` (`0x0144_0a30`), decoded in native via `expand_game_text` (any language).
- **Kernel help & key-item strings**:
  - `native/ffx-import/src/lib.rs`: added `0xa => "important"` to `kernel_name` and new `kernel_help` reading `NAME_HELP` string index 2 across `item`, `command`, `monmagic1`, `monmagic2`, `a_ability`, and `important`.
  - Exposed via `ffxu_kernel_help` (`native/include/ffx_unity_classic.h`, `FfxGame.KernelHelp`, cached in `UiText.KernelHelp`). Used as fallback when `MENU_HELP_MESSAGE` is empty during transitions.

## 3. The Page & Both Looks

- **Files**: `Runtime/UI/FieldMenu/ItemsState.cs` (zero-alloc `"FXIT"` v1 decoder), `ItemsModel.cs` (pure presentation model + change fingerprint), `ItemsDriver.cs` (B29 input planner/pacer), `ItemsPage.cs` (pooled UI Toolkit view, 0 DOM churn per frame), `Resources/ffxu-items.uss`.
- **Both looks**:
  - **Remastered**: deep translucent teal glass, soft gold focus accents, subtle separators, `ItemIcons` 2D icons, scrollbar, status pill badge, HP/MP target bars.
  - **Classic**: PS2 FFX navy blue gradients, crisp silver/yellow frame borders (`items-classic`), matching `FieldMenuView` / `Shop` Classic styling.
- **Responsive layout**: tested and verified across 4:3 (`1024×768`), 16:9 (`1861×1024`), and 21:9 (`2560×1080`) with centered safe bounds and zero overlap or clipping.
- **Party picker seam (B150)**: Target select is isolated cleanly behind `ItemsModel.TargetRows` + the side panel in `ItemsPage.cs`, ready to swap in B150's party picker once `lane/party-picker` lands its UI.

## 4. Inputs & Rules

- **B29 strict**: never writes inventory, equipment, or party memory; every action feeds the game's own virtual inputs (`Confirm`, `Back`, `Up`/`Down`/`Left`/`Right`) paced against live game cursor/state.
- **Keyboard & pad**: work natively through the game's own state machine; every focus shift updates the page immediately.
- **Mouse**:
  - Clicking a top-bar tab walks the bar cursor (auto-backing out of a sub-view first if needed) and confirms.
  - Clicking an item row walks row-first then column to the target slot, confirms usable items (entering Target Select) or only focuses greyed/unusable items without confirming, and in Manual Sort picks/swaps.
  - Clicking a Key Item moves focus to inspect its description without confirming.
  - Clicking a Sort choice (`Manual` / `Auto`) or Gear Sort row walks and confirms.
  - Clicking a Target row walks to that member and confirms if valid (or highlights if invalid/full HP; confirms immediately on All-target items).
  - Hover is CSS-only and never moves the game cursor or triggers actions.
  - Mouse wheel scrolls lists via Up/Down taps; mouse back button (`XButton1` / `Mouse3`) and the footer Back button send Back.
  - Wrong-way and stall guards abort any walk cleanly (`wrongWays=0, stalls=0` across all live runs).

## 5. General Check Cases Verified

- **Empty / minimal inventory & empty Key Items** (`--devsave=1`, 4:3 `1024×768`): 2 items, `keyItems=0`, Key Items tab greyed and click refused cleanly, Back presses verified.
- **Small inventory + sparse Key Items** (`--devsave=4` & `--devsave=7`): 5–7 items, Key Items with fixed-slot gaps (`count=4, firstSlot=2`), localized descriptions shown (`"Someone put heart and soul into making this."`).
- **Full inventory + full Equipment + 36 owned Key Items** (`--devsave=90`, 16:9 `1861×1024`): 59 items, 94 equipment rows, 50 key-item slots (36 owned), full scrolling to end (`11–30 / 112` and beyond), scrollbar thumb tracks position accurately.
- **Potion on hurt member & full-HP refusal** (`--devsave=7 --items-hurt-battle`, 21:9 `2560×1080`):
  - Full-HP member (Tidus, `520/520`): click refused cleanly, HP stayed `520`.
  - Hurt member (Wakka, `368/618` after self-attack in quick battle): Potion (`0x2000`, `countBefore=17`) healed `HP 368 -> 568`, count decremented, Back from Target Select returned to `ItemListUse`.
- **Phoenix Down outside battle**: In FFX, KO'd party members revive to 1 HP automatically after battle, and `item.bin` clears the field-usable bit (`+0x1c & 1 == 0`) on Phoenix Down (`0x2006`), so FFX greys out Phoenix Down in Triangle › Items › Use (verified live: `usable=0`, rendered greyed). KO target badges and target-mask valid/invalid handling are still implemented in `ItemsModel`/`ItemsPage` and verified in EditMode (`ItemsPageTests.ModelBuildsTargetSelectWithKoAndGreying`).
- **Sorting**: Manual item swap (`0 <-> 1`), Auto item sort, and Sort Equipment (`gearRows=3` on save 7, `gearRows=94` on save 90) all verified live.
- **Both looks & other Triangle pages**: Remastered and Classic toggled and photographed in every sub-state; `FieldMenuPagesTests` + live transitions confirm all other Triangle pages are unaffected.

## 6. Pictures (Local Only — Not Committed)

All inspected visually under `.scratch/items-page/`:
- `.scratch/items-page/shots/` (12 PNGs, `1861×1024`, `--devsave=90`, Remastered + Classic): `01-use-remastered.png` .. `12-key-items-classic.png` (Use, Bar focused, Scrolled, Target Select, Sort menu, Manual sort pick held, Equipment sort, Key Items).
- `.scratch/items-page/shots-43/` (10 PNGs, `1024×768` 4:3, `--devsave=1`, empty Key Items disabled).
- `.scratch/items-page/shots-219/` (12 PNGs, `2560×1080` 21:9, `--devsave=7 --items-hurt-battle`, hurt Wakka `368/618` in Target Select in both looks).

## 7. Cost (`x-left`, GPU windowed `1861×1024`, `--devsave=90 --items-cost=4`)

| State | `items-page` (ms) | Main-thread work (ms) | Render thread (ms) | GPU (ms) | GC |
| --- | --- | --- | --- | --- | --- |
| **Shut** (`n=1249`) | mean `0.0000`, p95 `0.0000`, p99 `0.0000` | mean `2.9431`, p95 `4.9081`, p99 `5.2854` | mean `0.7745`, p95 `1.0677`, p99 `1.3632` | mean `2.2288`, p95 `3.2802`, p99 `3.3226` | `172 B/f` |
| **Open** (`n=1084`) | mean `0.0032`, p95 `0.0151`, p99 `0.0162` | mean `3.3598`, p95 `4.9124`, p99 `5.4218` | mean `0.8834`, p95 `1.1844`, p99 `1.5195` | mean `2.5799`, p95 `3.9874`, p99 `4.0673` | `174 B/f` |

Exact `0.0000 ms` when shut; `0.0032 ms` mean (`0.0162 ms` p99) when open; effectively zero GC delta (`+2 B/frame`).

## 8. Files Changed

**New files (Items page, native observer, tests):**
- Native: `native/include/ffx_unity_items.h`, `native/ffx-unity-core/src/items.rs`, `native/ffx-unity-core/src/abi/items.rs`
- C# Interop & Page: `unity/FFXUnity/Assets/FFXU/Interop/FfxGame.Items.cs`, `Runtime/UI/FieldMenu/ItemsState.cs`, `ItemsModel.cs`, `ItemsDriver.cs`, `ItemsPage.cs` (replaced stub), `Runtime/UI/Resources/ffxu-items.uss`
- Tests: `Runtime/SelfTests/ItemsPageSelfTest.cs`, `Tests/EditMode/ItemsPageTests.cs`

**Modified existing native files:**
- `native/ffx-import/src/lib.rs`, `native/ffx-unity-core/src/classic.rs`, `src/abi/classic.rs`, `src/abi/mod.rs`, `src/game.rs`, `src/lib.rs`, `tests/smoke.c`, `native/include/ffx_unity.h`, `native/include/ffx_unity_classic.h`
- `unity/FFXUnity/Assets/FFXU/Interop/FfxGame.Content.cs`, `NativeMethods.cs`

**Minimal edits to shared FieldMenu / UI files (kept small for parallel page lanes):**
- `unity/FFXUnity/Assets/FFXU/Runtime/UI/FieldMenu/FieldMenuPage.cs` (+10 lines): added `Render(Snapshot, FfxGame?, UiText)`, `SyncLook()`, and `Pump(float, FfxGame?, GameInput?, bool)` to `IFieldMenuPage` with passthrough defaults on `FieldMenuPage`.
- `unity/FFXUnity/Assets/FFXU/Runtime/UI/FieldMenuView.cs` (+22/-3 lines): exposed `AnyPageOpen` and `ItemsPage`, forwarded `SyncLook()`, `Pump(...)`, and `open.Render(s, game, text)`.
- `unity/FFXUnity/Assets/FFXU/Runtime/UI/Ui.cs` (+14/-3 lines): checked `_field is { AnyPageOpen: true }` in `MenuUp()`/`MenuUpReasonForTest()` so the cursor stays visible while a page is open, and added cached `UiText.KernelHelp(int id)`.
- `unity/FFXUnity/Assets/FFXU/Tests/EditMode/FieldMenuPagesTests.cs` (+4/-18 lines): replaced the old 11-row `ItemsPage` stub assertion with `ItemsPageImplementsSectionBitThree`.

## 9. Tests Run

- **Native**:
  - `tools/native.sh clippy`: 0 warnings.
  - `cargo test --release -p ffx-unity-core --lib -- items::tests c_header abi::classic::tests::`: 13/13 passed.
  - `tools/native.sh build linux && tools/native.sh install-unity linux`: clean.
- **Unity EditMode**:
  - `tools/unity.sh check`: clean.
  - `tools/unity.sh test EditMode "FieldMenu|ItemsPage|ItemIcons"`: 45/45 passed (pre- and post-merge).
  - Full EditMode suite (`tools/unity.sh test EditMode`): 2042 passed, 10 skipped, 2 external `settings.json` live-play isolation guard flakes (`AudioResamplerTests`, `AutosaveKeeperTests` — tracked in `7f78b8a3`); reran `"AudioResamplerTests|AutosaveKeeperTests|ItemsPageTests|FieldMenuPagesTests"` -> 100% passed, 0 failed.
- **Live `--selftest-items-page` (0 exceptions, `wrongWays=0, stalls=0` on every run)**:
  - `x-boss` hidden `--devsave=7`: PASS (`items=7, keyItems=23`).
  - `x-boss` hidden `--devsave=4`: PASS (`items=5, keyItems=23`, 3 owned).
  - `x-boss` hidden `--devsave=90`: PASS (`items=59, gearRows=94, keyItems=50`, 36 owned).
  - `x-left` GPU windowed `1861×1024` `--devsave=90 --items-shots --items-cost=4`: PASS (12 shots + shut/open cost).
  - `x-left` headless 4:3 `1024×768` `--devsave=1 --items-shots`: PASS (`items=2, keyItems=0`, Key Items disabled).
  - `x-left` headless 21:9 `2560×1080` `--devsave=7 --items-hurt-battle --items-shots`: PASS (full-HP refusal + hurt-member Potion heal `368 -> 568` + 12 shots).
- **Regression sweep (`x-left`, post-merge)**:
  - `tools/xleft.sh --host x-left sweep 7 15 27`: **3/3 PASS exact** (`7: 9.282, 15: 6.897, 27: 6.669`; median `6.897`, worst `9.282`).
- Remote run folders `/data/shared/ffxu-runs/items-page` cleaned on both `x-left` and `x-boss`.

## 10. Owner-Check Text

- Open **Triangle › Items** on any save with items (and try one with a hurt party member):
  - Check the top bar (**Use**, **Sort**, **Equipment**, **Key Items**), two-column list with 2D icons, counts, greyed unusable items (e.g. Phoenix Down / Spheres), scrollbar, and localized help line at the bottom.
  - Press **Back / Esc** once from the item list: focus visibly moves up to the highlighted top bar (Back button changes to **Close**); press **Back / Esc** a second time to close Items cleanly back to the Triangle menu.
  - Click or press Confirm on a **Potion** to open Target Select, verify full-HP members refuse cleanly and a hurt member heals, try **Sort → Manual** (pick and swap two items), **Sort → Auto**, **Equipment** sort, and **Key Items** (hovering never moves selection; mouse wheel scrolls; mouse back button acts as Back).
  - Toggle **Remastered** and **Classic** looks (F7) and verify both look right and other Triangle pages behave normally.
