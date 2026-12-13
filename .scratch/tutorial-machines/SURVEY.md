# B304 `tutorial-machines` — Complete Survey of Tutorial Helper Machines & Consoles

Surveyed read-only across `FFX.exe`, all 19 `.swf` movies and all 397 `.ebp` event scripts in `FFX_Data.vbf`, all 5 `sa_menu` `.sbin`/`.sps2` screens (`test_proj`, `now_help`, `mon_boku`, `s_monitor`, `dvdcopy`), `TkMenuCtrlHelp` (slot `0xb`), `TkMenuCtrlTuto` (slot `0x16`), `SaveDataMachine` (`0x01c5`), and existing FFXU implementations (`native/ffx-unity-core/src/arena.rs`, `UI/Arena/`, `UI/FieldMenu/`, `UI/SaveLoadView.cs`, `UI/SkipTutorialButton.cs`, `UI/MessageView.cs`).

## 1. Executive Summary

- **None of the 19 `.swf` Flash movies** in `FFX_Data.vbf` are tutorial helper consoles (`box*.swf` is PC control/booster tip popups; `saveload_*.swf` is save/load & Al Bhed Primer Compilation).
- **Every world tutorial helper machine ("Sphere Monitor")** uses object model **`0x5010` (`20496`)** and opens FFX's **`sa_menu`** engine via `Native_MenuOpen(0x40400003 | resumeFlag)` -> **`TkMenuCtrlHelp` (slot `0xb`, `MainMask` bit 11 = `0x800`)** -> `sa_menu_start(3)` -> **`SA_MENU_SBIN == 11` (`s_monitor`, 34 pages)**.
- There are **12 real-world Sphere Monitor rooms** across Spira (+ 1 debug copy `dbg_nagi0000`, + 2 debug test maps `test22` & `zooo0000`). Each machine sets `SaveFields.SphereMonitor` (`ScriptStorage + 0xea`) via `Native_020d_SaveEventEASet(id)` before opening `s_monitor`.
- From inside `s_monitor`, selecting a menu entry either:
  1. Browses **Basic Controls** (3 full-screen diagram pages) or **Basic Terms** (2-column grid of 12 topics -> 12 illustrated/text article pages explaining Battle Mode, CTB Window, Trigger Commands, Overdrives, Change Weapon/Armor, Defend, Switch, Damage Indicators, The Info Window, Overkill, Elements, Status Ailments) inside `s_monitor` itself;
  2. Launches an **interactive menu tutorial** (`Using the Sphere Grid`, `Opening Locks on the Sphere Grid`, `Customizing Equipment`) by returning `HELP_EXT_MODE (0x0186a228) == 0` -> script calls `Native_MenuOpen(0x40800000 | HELP_EXT_ARG)` -> **`TkMenuCtrlTuto` (slot `0x16`, `MainMask` bit 22)**; or
  3. Launches a **Fiend Info practice battle** (`Pages 2–9`, local area fiends for `SphereMonitor` IDs `2..9, 11`) by returning `HELP_EXT_MODE != 0, != 3` -> script looks up `(battle_id, ..., underwater)` in `0x00c86e28`, calls `Native_7002_BtlLabelExe`, restores HP/MP, and reopens `s_monitor` with `0x40408003` (`FindRecordAt` resume).
- **Sibling `sa_menu` screen — Triangle › Help (`now_help`, `SA_MENU_SBIN == 5`, `MainMask` bit 11 = `0x800`, 155 pages)** uses the exact same `sa_menu` engine, the **exact same 12 `helpgra` diagram textures (`help19`–`help30`)**, the same 2-column grid layout (Basic Terms & Overdrive Modes), and the same off-screen `Dummy` cancel target pattern on article pages. Fixing `sa_menu` generically covers both `s_monitor` (all 12 tutorial machines) and `now_help` (Triangle › Help) with one shared observer and UI.

## 2. Census of Every Tutorial Machine, Console, and Related Screen

### 2.1 World Tutorial Helper Machines — Sphere Monitors (Model `0x5010` / `20496`)

Every machine below runs the identical script loop: `0x020d(id)` -> `0x401d(0x40400003 | i0)` (`TkMenuCtrlHelp`, `MainMask` bit 11, `SA_MENU_SBIN == 11` `s_monitor`), dispatching either `0x401d(0x40800000 | arg)` (`TkMenuCtrlTuto`, bit 22) or `0x7002` (tutorial battle) and looping with `i0 = 0x8000`.

| # | Room (`ebp`) | Map ID | Location | Worker | `0x020d` ID | Main Menu (`s_monitor`) | Local Fiend Info Page & Practice Fiends | FFXU Today |
|---|---|---|---|---:|---:|---|---|---|
| 1 | `bsvr0200` | `60` (`0x03c`) | Besaid - Crusaders Lodge | w13 | `0` | Page 14 (Tutorials, Basic Controls, Basic Terms) | None | **Broken / Stubby** (`ArenaPage` Generic fallback: drops all 12 diagrams, leaks `Directional Button SE` as title, breaks 2-col grid, raw text dump) |
| 2 | `ptkl1400` | `152` (`0x098`) | Kilika - Inn | w9 | `1` | Page 14 (3 sections) | None | Same (`ArenaPage` Generic fallback) |
| 3 | `lchb1000` | `170` (`0x0aa`) | Theater - Entrance (Luca) | w16 | `2` | Page 13 (4 sections) | Page 6: Bomb (`m193`), Dual Horn (`m055`) | Same |
| 4 | `mihn0300` | `171` (`0x0ab`) | Highroad - Agency | w16 | `3` | Page 13 (4 sections) | Page 6: Bomb (`m193`), Dual Horn (`m055`) | Same |
| 5 | `mihn0600` | `59` (`0x03b`) | Highroad - North End | w33 | `4` | Page 13 (4 sections) | Page 8: Funguar (`m214`), Garuda (`m044`), Basilisk (`m185`) | Same |
| 6 | `djyt0200` | `210` (`0x0d2`) | Djose - Inn | w12 | `5` | Page 13 (4 sections) | Page 5: Basilisk (`m185`), Ochu (`m189`) | Same |
| 7 | `guad0100` | `243` (`0x0f3`) | Guadosalam - Inn | w12 | `6` | Page 13 (4 sections) | Page 3: Larva (`m209`), Iron Giant (`m181`) | Same |
| 8 | `kami0100` | `263` (`0x107`) | Thunder Plains - Agency | w11 | `7` | Page 13 (4 sections) | Page 4: Larva (`m209`), Iron Giant (`m181`), Chimera (`m087`), Xiphos (`m217`) | Same |
| 9 | `maca0100` | `215` (`0x0d7`) | Lake Macalania - Agency | w17 | `8` | Page 13 (4 sections) | Page 7: Chimera (`m087`), Xiphos (`m217`) | Same |
| 10 | `bika0000` | `129` (`0x081`) | Oasis (Bikanel) | w9 | `9` | Page 13 (4 sections) | Page 2: Cactuar (`m208`), Zu (`m045`) | Same |
| 11 | `hiku0500` | `265` (`0x109`) | Airship - Corridor | w16 | `10` | Page 14 (3 sections) | None | Same |
| 12 | `nagi0000` | `223` (`0x0df`) | Calm Lands - South | w62 | `11` | Page 13 (4 sections) | Page 9: Coeurl (`m089`), Malboro (`m064`), Bashura (`m067`), Ghost (`m050`) | Same |
| — | `dbg_nagi0000` | debug | Calm Lands (debug copy) | w62 | `11` | Page 13 | Page 9 | Same (debug) |
| — | `test22`, `zooo0000` | debug | Debug test maps | w0/w1 | var/`3` | Page 13/14 | Varies | Debug only |

Tutorials submenu (`Page 16 Point Jump` -> `Pages 10–12`, gated by `StoryProgress` / `AtelGetScenarioFlag`):
- `<= 749` -> Page 10: `Using the Sphere Grid` (1 item)
- `750..1091` -> Page 11: `Opening Locks on the Sphere Grid`, `Using the Sphere Grid` (2 items)
- `> 1091` -> Page 12: `Customizing Equipment`, `Opening Locks on the Sphere Grid`, `Using the Sphere Grid` (3 items)

### 2.2 Other Consoles, Help Menus, and Tutorial Paths (Verified Census)

| System / Console | Rooms / Map IDs | Worker / Model / Script Call | Engine Path | FFXU Today |
|---|---|---|---|---|
| **Triangle › Help** | Global (Triangle menu) | `TkMenuCtrlMain` -> slot `0xb` mode `1` | `TkMenuCtrlHelp` (`MainMask` bit 11), `SA_MENU_SBIN == 5` (`now_help`, 155 pages) | **Partially broken** (`ArenaPage` Generic fallback: drops all 12 `helpgra` diagrams, breaks 2-col grids on Basic Terms p3 & Overdrive Modes p25, mislabels Back as Exit on article pages, mixes footer hints into body) |
| **Monster Arena** | `nagi0700` (map `307`) | w2/w14 -> `0x401d(0x40400002 \| ...)` | `TkMenuCtrlHelp` (`MainMask` bit 11), `SA_MENU_SBIN == 8` (`mon_boku`, 31 pages) | **Works** (B289 `ArenaPage`) |
| **Al Bhed Compilation Spheres** | `bjyt0000` (48), `mihn0300` (171), `maca0100` (215), `hiku0500` (265), `azit0700` (275) | Model `0x5045` (`20549`) -> `Native_01c5_AlBhedDictionary` | `SaveDataMachine` states `0x15..0x1b` -> Flash `saveload_*.swf` | **Works** (`SaveLoadView` + `FlashScreens.cs`) |
| **Luca Sphere Theater** | `lchb1100` (158), `lchb1200` (184) | w6 -> `Native_0236_MsgGetText` + `Native_0237_BuildChoiceText` | ATEL choice message windows | **Works** (`MessageView`) |
| **Story Menu Tutorials** | `cdsp0000` (Sphere Grid), `guad0000` (Customize), `genk0000` (Aeons), `lmyt0100` (Aeons/Overdrive), `nagi0000` (Overdrive), + `s_monitor` Tutorials submenu | `0x401d(0x40800000 \| entry)` | `TkMenuCtrlTuto` (slot `0x16`, `MainMask` bit 22) running slots `0x13`/`0x09`/`0x07`/`0x15` | **Works** (B32 `SphereGridView`, B196/B211 `AeonsPage` / `CustomizePage` / `OverdrivePage` / `TutorialPage`, `SkipTutorialButton`) |
| **Tutorial Battles** | Besaid Road (`bsil07_50..54`) + Sphere Monitor Fiend Info practice battles (`g_00c86e28`) | `Native_7002_BtlLabelExe` | Battle engine + `TODrawAMES*` battle windows | **Works** (Battle HUD + B47 `MessageView` rect placement) |
| **Blitzball Tutorial** | `bltz0200` / `bltz0005` | ATEL choice window -> Blitzball demo | `MessageView` + Blitzball engine | **Works** (`MessageView` + Blitzball UI) |

## 3. Root-Cause Breakdown of Every Defect on `s_monitor` (`sbin == 11`) & `now_help` (`sbin == 5`)

Inspecting `native/ffx-unity-core/src/arena.rs`, `ArenaState.cs`, `ArenaModel.cs`, and `ArenaPage.cs` against the live `.sps2` / `.sbin` records reveals **six concrete defects**:

1. **All `kind == 6` illustrations (`help19`–`help30`) are discarded (`arena.rs:394`).**
   - `arena.rs` skips every record where `kind != 0 && kind != 3`.
   - Both `s_monitor` (pages 19–26, 28–31) and `now_help` (pages 5–12, 14–17) rely on 12 localized HD diagrams at `ffx_data/gamedata/ps3data/help{,_us,_fr,_es,_de,_it,_kr,_ch}/helpgra/d3d11/help{19..30}.dds.phyre` (already decodable at runtime via `FfxGame.TextureNow("runtime", path, 0)` — zero game assets in git).
   - Without them, **Basic Controls (Normal / Battle / Menu)** are **completely blank** pages, and 9 of 12 **Basic Terms** articles are missing their labeled diagrams (Battle Mode 1–4 callouts, CTB bar, Trigger Command badge, Overdrive gauge, Weapon/Armor bar, Switch icon, Damage numbers, Sensor Info window, Overkill badge).
2. **Stray audio-trigger record leaks as Page Title (`s_monitor` Page 18 `r01`).**
   - On `s_monitor` Page 18 (`Basic Terms`), `r01` (`"Directional Button SE{0b:f0}..."`, invoking `CALL(fn=8)` SFX) was authored at `(75, +13)` instead of `y < 0`, hidden on PS2 only because `r02` (a `511×415` full-screen `kind == 1` background sprite) paints over it.
   - `arena.rs` ignores `kind == 1` z-order and emits `r01`, so `ArenaModel.BuildGeneric` picks `"Directional Button SE"` as the page's Title!
   - General fix: track the last full-screen background sprite (`kind == 1`, `w >= 500 && h >= 400`, `x <= 4 && y <= 4`) on each page and skip non-focusable `kind == 0` records occluded behind it (plus off-screen records).
3. **Missing `AtelGetSphereMonitor` getter (`0x0077_2730`, index 11) and 1-frame jump pages (`s_monitor` pages 0, 15, 16).**
   - `eval_getter` in `arena.rs` omits `0x0077_2730`, returning `0` instead of reading `u16` `SaveFields.SphereMonitor` (`ScriptStorage + 0xea` = `0x0112cd66`).
   - `s_monitor` pages `0`, `15` (`Fiend Jump`), and `16` (`Point Jump`) are 1-frame script branch pages (just like `mon_boku` page `0`); skipping them prevents 1-frame flashes of `"Fiend Jump"` / `"Point Jump"`.
4. **Two-column topic grids collapse into an interleaved single column.**
   - `s_monitor` Page 18 (`Basic Terms`: 12 topics across `x=101` and `x=298`) and `now_help` Page 3 (`Basic Terms`) / Page 25 (`Overdrive Modes`: 9 modes across 2 columns) have 4-way navigation links (`U/D/L/R`), but `ArenaModel.BuildGeneric` flattens them into a single `(Y, X)`-sorted list so Left/Right keys jump visually across alternating rows.
5. **Off-screen `Dummy` target records hide Back/Exit navigation on article pages.**
   - On `s_monitor` Pages 19–33 and `now_help` Pages 5–19 (and text reference pages), `ML_TARGET` is an off-screen `Dummy` record (`y = -42..-55`) holding `Nav[7] = NavOtherPage` (`Cancel -> back`). Because `arena.rs` drops `y < 0` records, `target_rec == -1`, `navSource == null`, and `IsExitBack` wrongly shows `"Exit"` instead of `"Back"`.
   - General fix: preserve target's `can_back` / `can_exit` / `has_prev` / `has_next` flags directly on the header (or inspect `target` even when off-screen) so article pages always know `Cancel` returns to the parent menu (`Back`) rather than closing (`Exit`).
6. **Unstyled raw dump for Tutorial Console / Help articles, mixed footer hints, and stripped highlight colors.**
   - `ArenaModel.BuildGeneric` dumps footer hints (`y >= 340`, e.g. button prompts) into the body list instead of the footer bar, strips `{0a:b1}..{0a:41}` term highlights (using `UiText.Raw` instead of `MessageView.Markup` on article prose), and has no dedicated layout for:
     - **Menu List** (`s_monitor` main menu, Fiend Info list, Tutorials list, Basic Controls list; `now_help` submenus & multi-page Auto-Abilities list with Prev/Next pager),
     - **Two-Column Topic Grid** (`Basic Terms`, `Overdrive Modes`),
     - **Diagram & Illustrated Article** (header title + localized `helpgra` diagram loaded via `FfxGame.TextureNow("runtime", ...)` + formatted rich-text body + 2×2 numbered callout cards on `Battle Mode`, or stats rows for `kind == 3` value records on `now_help` Page 1).

## 4. Implementation Plan (Reusing B289 `arena.rs` / `UI/Arena/` and B47/B196 Readers)

Because **both** `s_monitor` (`sbin == 11`, all 12 world tutorial machines) and `now_help` (`sbin == 5`, Triangle › Help) live on the exact same `sa_menu` engine (`MainMask` bit 11, slot `0xb`), we extend B289's observer and UI cleanly rather than building a second reader:

1. **Native (`native/ffx-unity-core/src/arena.rs`, `native/include/ffx_unity_arena.h`):**
   - Implement getter `11` (`0x0077_2730`, `AtelGetSphereMonitor`, `u16` at `0x0112_cd66`) in `eval_getter`.
   - Skip `s_monitor` 1-frame jump pages (`page == 0 || page == 15 || page == 16`) just like `mon_boku` page `0`.
   - Track full-screen background sprites (`kind == 1`, `w >= 500 && h >= 400`, `x <= 4 && y <= 4`) and drop non-focusable `kind == 0` records occluded behind them (fixing `s_monitor` Page 18 `r01` `"Directional Button SE"` structurally, with zero hardcoded text).
   - Emit visible `kind == 6` (`PIC`) records with their `pic_id` (`+0x16` + `slot18`), PS2 `(x, y)`, and display `(w, h)` from `to::menu_picture_size` (encoded cleanly in `"FXAR"` v1/v2 or reusing existing `ArenaItem` fields — e.g. `Kind == 6`, `CaptureIndex = pic_id`, `BaseX = pic_w`, `BaseY = pic_h`, keeping `"FXAR"` v1 wire-compatible or bumping cleanly with tests!).
   - Inspect `ML_TARGET` even when off-screen (`Dummy` record on article pages) and set header flags `FLAG_TARGET_CAN_BACK` / `FLAG_TARGET_CAN_EXIT` so `Back` vs `Exit` is exact on every page.
2. **C# Model, Driver, and Field-Menu UI (`UI/Arena/` + dedicated `TutorialConsole` / `Help` presentation inside the bit-11 page):**
   - Reuse `ArenaState` & `ArenaDriver` (BFS shortest-path taps, B85 first-click-focus / second-click-confirm / cursor-drift abort, B29 owned taps cleared on close/block/focus-loss/player-input, 0 B/frame idle wire hashing).
   - Add a pure `TutorialConsoleModel` (or extend `ArenaModel` with clean `HelpMenu`, `HelpTwoColumn`, `HelpArticle` screen kinds when `Sbin == SbinSphereMonitor || Sbin == SbinHelp`) that structurally classifies:
     - Header title & context subtitle (e.g. `Sphere Monitor` vs `Help`, plus dynamic contextual help line at `y < 65`),
     - Footer hint (`y >= 340`, decoded with `UiText.Raw` for live `ButtonGlyphs`!),
     - Single-column selectable list (`Tutorials`, `Fiend Info`, `Basic Controls`, `now_help` lists),
     - Two-column selectable grid (`Basic Terms`, `Overdrive Modes`),
     - Illustrated / text article view (optional localized `helpgra` `Texture2D` loaded once per `(lang, picId)` via `FfxGame.TextureNow("runtime", ...)` and cached/disposed cleanly + rich-text prose via `MessageView.Markup` preserving `{0a:b1}` term highlights + 2×2 callout cards when multiple non-focusable text blocks sit below a diagram + `kind == 3` live value readout on `now_help` Page 1).
   - Style both **Remastered** (teal glass + `FieldMenuBackdrop`) and **Classic** (PS2 translucent navy, square borders, yellow highlights), syncing look on every `Render()` before the zero-alloc early return.
   - Keep `UserSettings.AutoSkipTutorials` note in mind: when a player explicitly opens a tutorial from `s_monitor`, `SkipTutorialButton` / `TkMenuCtrlTuto` runs cleanly; verify live on `kami01` (devsave 52) and `bsvr02` (or `ptkl14` devsave 14) + `now_help` (Triangle › Help)!
3. **Lua vs C# rationale:** Core `IFieldMenuPage` screens on `MainMask` bit 11 must remain in C# because they replace FFX's own built-in menus (always active when Lua mods are disabled or in automated runs), read `"FXAR"` binary state with 0 B/frame idle cost, decode localized `.dds.phyre` textures at runtime, and drive scan-code taps through `GameHost`.
