ready 127827566

# B392 aeons-page-ux

## Root causes

1. **Placeholder letter on fast scroll:** `AeonsPage` and `AeonPreviewPane` called `EnemyModelPreview.SetModel`, which destroyed the previous instance and reloaded/re-instantiated/re-framed asynchronously on every aeon switch, while `SyncTile`/`ShowAvatar` showed `_initial` whenever `!Ready` (causing 2-4 letter frames per step even when the `ClassicLibrary.Asset` was already cached).
2. **Double/triple Back with no UI change:** `TkMenuCtrlSummon` has three states (`Tabs 6`, `AeonList 0xd`, `Status 0xf`) that all draw the identical Status/Roster layout on `AeonsPage`. Pressing Back on the roster (`0xd`) stepped into `Tabs (6)` with no visible change (only the footer hint changed), requiring a second Back to leave (or three from `0xf`).
3. **Yojimbo / Magus Sisters Abilities confusion & stale tab highlight:** `AeonsModel.BuildTabs` showed FFX's raw `Window[0].Cursor` even while the roster was on screen (lighting `Abilities` while showing the roster after backing out), and `ClickTab` silently ignored `Abilities` for aeons `> 13` (Yojimbo, Magus Sisters) instead of showing an explanatory view.
4. **Device parity gaps:** At `0xd`, `0x12`, and `0x1a`, FFX ignores Left/Right (so pad/keyboard couldn't switch tabs directly) and ignores L1/R1 inside `Abilities`/`Attributes`; mouse-only had no way to switch aeons while inside `Abilities`/`Attributes` without leaving the tab.

## Changes

- **`62bfb7173` — Preload aeon models and hide loading letter:**
  - Added `AeonModelCache.cs` (`StateView3D.LateUpdate` / `OnDestroy`, `RealDataIsolation`): background startup preloader for all 10 playable aeon models (`s001..s004`, `s006..s011` from `g_PlayerModels[8..17]`), yielding during active map transitions/loads and loading meshes, textures, battle idle clips, rigid-part bases, and pre-framed square+round offscreen instances once, kept resident and inactive (`SetActive(false)`) when unused. `--no-aeon-preload` disables for comparison.
  - Updated `EnemyModelPreview.cs` to borrow resident staged entries for `idle: true` previews and render frame 0 synchronously on switch (`Ready == true` immediately).
  - Updated `AeonsPage.SyncTile` and `AeonPreviewPane.ShowAvatar` (fixing the whole class): show the initial letter only when a model is missing (`id == 0`) or failed, never while loading or once loaded.
- **`3f8b58c8a` — One-Back, Yojimbo abilities, and device parity:**
  - `ExtraMenusDriver.cs`: added `Goal.Leave` so one `Back` from `AeonList (0xd)`, `Status (0xf)`, or `Tabs (6)` taps Cancel through non-visible intermediate states to exit Aeons (`0x22`), while Back from `Abilities`/`Attributes`/Dialog still performs one Cancel (visible change). Mapped `CommandStatus` to `ExtraWhere.AeonList` (never entering dead `0xf`). Added `ReturnToRoster` and `ClickAeon(..., returnTab)` to preserve the open view across aeon switches.
  - `ExtraMenusModel.cs` & `ExtraStyledPage.cs`: synced active tab strictly to the visible view (Status on roster, Abilities on Growth/refused-Abilities, Attributes on Stats), added `RefusedAbilitiesView` / `EmptyMessage` (`"<AeonName> can't learn abilities."`), truthful hints, and `ExtraRebuildKey`/`SuppressPlayerActed`.
  - `GameInput.cs`, `AeonsPage.cs`, `FieldMenuView.cs`, `ffxu-aeon-pages.uss`: added pre-poll `AeonsPage.SyncNav` for Left/Right tab switching from any view, L1/R1 aeon switching inside sub-views, 1-Back Cancel from roster/refused-Abilities, and Confirm withholding on Status/Roster (preventing dead `0xf`). Added `‹`/`›` aeon switcher buttons on the left card and fixed Classic active refused-tab pill contrast (`#0a0e28` on `#fff27a`).
- **`127827566` — Tests, live self-test, and docs:**
  - Added EditMode tests in `AeonsPageTests.cs`, expanded `AeonPagesSelfTest.cs` (preload wait/metrics, 20-step fast scroll 0-letter check, Yojimbo Abilities Remastered+Classic shots and 1-Back, Attributes `›` button, mouse/keyboard/gamepad-only runs), and documented B392 in `docs/dev-tools.md`.
- **Lua API:** Stayed in C# because offscreen 3D model caching (`EnemyModelPreview`/`ClassicLibrary`), pre-poll DirectInput withholding (`GameInput`), and `TkMenuCtrlSummon` state-machine driving are core engine subsystems; `FieldMenuView.OpenExtraMenus` already exposes extra-menu state to Lua API 8.

## Tests that failed first

Before implementing the fixes, `tools/unity.sh test EditMode "AeonsPageTests"` ran **36 tests: 32 passed, 4 failed**:
- `OneBackFromRosterOrStatusLeavesAeonsCompletely` — failed: `one Back from 0xd leaves Aeons ([d>3 Cancel] )`
- `LetterIsNeverShownWhileLoadingAndOnlyShownOnFailure` — failed: `never draw the letter while a model is loading`
- `YojimboAbilitiesTabIsReachableShowsMessageAndLeavesCleanly` — failed: `Abilities tab active`
- `RosterViewHighlightsStatusTabNotStaleTabCursor` — failed: `Status tab active when roster is shown`

## Device parity census (`AeonsPage`)

| Action | Pad-only (before -> after) | Keyboard-only (before -> after) | Mouse-only (before -> after) |
|---|---|---|---|
| **Tabs** (`Status`/`Abilities`/`Attributes`) | Required Back -> Left/Right -> Confirm -> Confirm -> **D-pad/Stick Left/Right switches tabs directly from any view** | Required X -> Left/Right -> Enter -> Enter -> **Left/Right (or A/D in own-mode) switches tabs directly from any view** | Status pushed dead `0xf`; Yojimbo Abilities ignored -> **Click any tab; Status returns to roster, Yojimbo Abilities opens message view** |
| **Aeon list / switching** | Up/Down/L1/R1 at `0xd` only; dead inside sub-views -> **Up/Down on roster; L1/R1 switches aeon from roster AND inside Abilities/Attributes** | Up/Down/S/D at `0xd` only -> **Up/Down on roster; S/D (L1/R1) switches aeon from roster AND inside Abilities/Attributes** | Roster click only; none inside sub-views -> **Roster row click + `‹`/`›` buttons on left card work in every tab** |
| **Abilities (incl. Yojimbo/Magus)** | Confirm buzzed on Yojimbo, stale tab lit -> **Left/Right reaches Abilities; Yojimbo/Magus shows `"<Aeon> can't learn abilities."` with clean Back** | Same -> **Same: reachable, inline message, clean Back** | Click ignored on Yojimbo/Magus -> **Click opens inline message view without buzzing game** |
| **Teach ability** | Up/Down + Confirm -> Yes/No -> Up + Confirm -> **Works (unchanged)** | Up/Down + Enter/C -> Yes/No -> Up + Enter/C -> **Works (unchanged)** | Wheel/bar scroll, hover cost, click row -> Yes/No click -> **Works (unchanged)** |
| **Attributes / Stats** | Up/Down + Confirm -> Yes/No -> **Works + L1/R1 flips aeon staying on Attributes** | Up/Down + Enter/C -> Yes/No -> **Works + S/D flips aeon staying on Attributes** | Wheel/bar scroll, hover cost, click stat -> Yes/No click + **`‹`/`›` flips aeon staying on Attributes** |
| **Back / Leave** | 2 Backs from roster (`0xd -> 6 -> exit`), 3 from `0xf` -> **1 East/Cancel leaves from roster; 1 returns from sub-view/dialog/Yojimbo-Abilities** | 2 Backs from roster, 3 from `0xf` -> **1 X/Cancel leaves from roster; 1 returns from sub-view/dialog/Yojimbo-Abilities** | 2 clicks from roster, 3 from `0xf` -> **1 Back click leaves from roster; 1 returns from sub-view/dialog/Yojimbo-Abilities** |

## Pictures inspected

- **Owner reports (6 inspected first):** `2026-12-15_1724_kino09` (Ifrit on Status/Roster), `1727_kino09` (Anima at `0xd`), `1727_kino09_2` (Anima at `6`: visually identical to `0xd` except footer hint), `1728_kino09` (Yojimbo on roster with stale `Abilities` tab lit), `1730_kino09` (Bahamut on Attributes), `1730_kino09_2` (Bahamut on Status/Roster).
- **Live x-left final shots (`.scratch/aeons-page-ux/shots/`):**
  - `aeons-remastered.png` / `aeons-classic.png`: Valefor 3D model, `‹`/`›` switcher buttons, `Status` tab active, `Aeons · 10` roster, truthful footer (`▲ ▼ or S/D aeon · ◄ ► tab · Back leaves`) in both looks.
  - `yojimbo-abilities-remastered.png` / `yojimbo-abilities-classic.png`: Yojimbo 3D model, `Abilities` tab active (readable dark text on teal in Remastered and dark navy `#0a0e28` on yellow `#fff27a` in Classic), centered `"Yojimbo can't learn abilities."` in place of empty list, footer `"◄ ► tab · S/D aeon · Back to roster"`.
  - `attributes-remastered.png` / `attributes-classic.png`: Mindy 3D model with `‹`/`›` buttons, `Attributes` tab active, 10-row list + cost card in both looks.
  - `abilities-remastered.png` / `abilities-classic.png`: Valefor 3D model, `Abilities` tab active, 61-row list + cost card in both looks.
  - `aeon-04-bahamut.png`: Bahamut 3D model with rigid back wheel properly attached via preloaded bases.

## Cost (x-left `--exclusive`, Vulkan, 1861x1024, devsave 109)

`GPU during the run: others 0.5% on average, 1.2% at most (19:26:16 gnome-shell:1.2), over 24 samples; GPU busy 40% on average; shader clock 800-1935 MHz, memory clock 100-875 MHz; box CPU busy 19% on average, 29% at most`

- **Startup background preload (all 10 aeons):** `10/10 ready, 0 failed` in **3.68 s** background on x-left (**2.84 s** on x-boss), yielding to active map transitions (0 ms added to room reveal; total self-test wall time 39 s without preload vs 42 s waiting on preload on x-boss). Resident memory delta: **+51.8 MB** Unity total allocated (`+51.9 MB` on x-boss), **+0.0 MB** managed GC heap.
- **Shut (5 s, n=1430):** main-thread work mean **3.07 ms** (p95 **6.57 ms**), render thread mean **1.26 ms** (p95 **1.84 ms**), GPU mean **2.45 ms** (p95 **3.75 ms**), styled pages **0.0000 ms** (0 calls).
- **Open Aeons (5 s, n=564):** main-thread work mean **8.21 ms** (p95 **9.09 ms**), render thread mean **2.33 ms** (p95 **2.81 ms**), GPU mean **4.67 ms** (p95 **4.75 ms**), styled pages mean **0.140 ms** (p95 **0.177 ms**), `pages-gc` **0 B/frame** over 864 calls.
- **Open Customize (5 s, n=647):** main-thread work mean **6.99 ms** (p95 **7.86 ms**), render thread mean **1.85 ms** (p95 **2.27 ms**), GPU mean **4.54 ms** (p95 **4.62 ms**), styled pages mean **0.021 ms** (p95 **0.045 ms**), `pages-gc` **0 B/frame** over 946 calls.

## Checks

- `tools/unity.sh check`: **PASS** (`FFXU compile ok`).
- `tools/unity.sh test EditMode "AeonsPage|FieldMenu|MenuModel|Aeon"`: **PASS** (`131/131 passed, 0 failed, 0 skipped`).
- `tools/unity.sh test EditMode "AeonsPage|FieldMenu|MenuModel|Aeon|MirroredModelCull"`: **PASS** (`142/142 passed, 0 failed, 0 skipped`).
- Live x-left (`--exclusive`, devsave 109, 10 aeons incl. Yojimbo & Magus Sisters): **PASS** (`aeons=10 readback=10 customize=True`, `fast-scroll: steps=20/20 frames=154 letter-frames=0 loading-frames=0`, `tab storm: 20 clicks, 21 taps, 0 stray`, `Attributes next-aeon button` PASS, `Yojimbo/refused Abilities` + 1-Back PASS, `1 mouse Back` leaves PASS, `keyboard-only PASS`, `gamepad-only PASS`, `log-scan: 0 exceptions`).
- Live x-boss (`--headless`, devsave 109, with and without `--no-aeon-preload`): **PASS** (both exit 0, 0 exceptions; preload `10/10` in 2.84 s, `letter-frames=0`).
- `tools/xleft.sh sweep 7 15 27`: **PASS** (`3/3 self-checks PASS; 3 exact map/update matches; 3/3 within 12/255; mean RGB 9.221 / 6.891 / 6.681`, median 6.891 / worst 9.221).
- `python3 -I tools/check-privacy.py`: **PASS** (`privacy: clean`).

## Leftovers in `.scratch/` and cleanup

- Kept in `.scratch/aeons-page-ux/`: `PROMPT.md`, `REPORT.md`, `xleft-exclusive-cost.log`, `sweep-7-15-27.md`, and 9 cited shots under `shots/`.
- Removed `.scratch/xleft/`, `.scratch/sweep/`, `.build/player/`, and temp Unity logs; ran `tools/xleft.sh clean --all` on both `x-left` and `x-boss`.
