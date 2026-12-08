ready f450df9e

# B150 party-picker: report

The branch is `lane/party-picker`, with ffxu-dev merged in at f450df9e. The code is complete at eae7d7e7, and this
report is committed on top. Both run folders are cleaned (x-left and x-boss).

Summary:

- The page split is done.
- The game's character-select state is read natively.
- The 3D picker covers all five member selects and Items › use on whom.
- The Status strip works with L1/R1.
- 3 and 7 members, 4:3 / 16:9 / 21:9, both looks: all PASS live.
- The picker's work is 0 while shut and 0.31 ms mean while open.
- The first open's worst frame is 19-28 ms (all 7 models are posed before the open).
- 20 cycles grow nothing.
- Full EditMode passes, and the sweep is exact.

Open points for the lead:

- No save has Seymour, so he is checked in EditMode only.
- The first-open worst frame is 28 ms on x-left at 1280x720. The remaining cost is building the cards and the first
  outline draw; staging is already 0.
- 404 B/frame is allocated while open (not traced further).
- The Status panel stays teal in Classic; that is the page lane's to restyle.

## 1. The page split (step 1, fb43b6ba)

`Runtime/UI/FieldMenuView.cs` now owns the main menu, Formation (B117) and the Sphere Grid, plus the routing. Every
other section is its own class in `Runtime/UI/FieldMenu/`:

- `ItemsPage`, `AbilitiesPage`, `EquipmentPage`, `StatusPage`, `OverdrivePage`, `ConfigPage`, `HelpPage`
- the shared base and interface in `FieldMenuPage.cs`

The interface is `IFieldMenuPage`:

- `Bit`: the `Menus.MainMask` bit that opens the page
- `Title`
- `Open`
- `Show(bool)`
- `Render(Snapshot, UiText)`, called once per game update
- `Rows`: a `MenuList` that walks the game's cursor (B29), or null
- `StripHost`: added in step 4

`IFieldMenuText` lets a page build its rows without the game. `FieldMenuPagesTests` builds every page's rows from a
fixed snapshot and checks they are the same as before the split.

## 2. The game's character-select state (step 2, 24289e04)

There is a native read-only observer, `native/ffx-unity-core/src/party_picker.rs`. It runs at the update boundary,
does no allocation, and makes one mask read while no menu is open. Its result is a 64-byte FXPP record, exported
as `ffxu_party_picker_state` with the header `native/include/ffx_unity_party_picker.h`. C# reads it through
`Interop/FfxGame.PartyPicker.cs` → `PartyPickerState.Read`, once per update, only while the field menu is open
(`PartyPickerView.Render`). It covers every place the game picks a member:

- **The member select**, after Abilities / Equipment / Status / Overdrive / Sphere Grid in the option list:
  - State: `TkMenuCtrlMain` states 6 and 7.
  - Rows: `g_TkMenuPlayers` `0x01841c14`.
  - Cursor: `0x01841c28`, wrapping over ListMax2 `0x01841c20`.
  - Rows the player can choose: ListMax `0x01841c1c`, or ListMax2 while ignore-join `0x01840870` is set. Rows past
    it are greyed and refuse confirm.
  - The option being opened: `0x01871568[0x01871548]`.
- **The target window of Items › Use and Abilities › cast** (window `0x0186a39c`, control `0x008c7430`):
  - Cursor: `+0x48`.
  - Input is taken in state 5.
  - One target or all: `0x0186a391`.
  - The rows it draws in colour (the others grey): mask `0x0186a3a4`.
  - Aeon rows: `+0x58`.
- **Inside a member page** (MainMask bits 0x4, 0x10, 0x40, 0x200000): L1/R1 step the same cursor over the rows the
  player can choose.
- **Prefetch:** while the plain option list is up, the record carries its rows in mode None. The models load before
  any select opens.
- **Models:** each member's model comes from `PLAYER_MODELS` `0x00c423a0`.

This is checked by native tests (5/5) and clippy, and by the EditMode `PartyPickerTests` (record parsing, the
model's row order, greying, cursor, Target single/all). Nothing is ever written to game memory. Every change goes
through the game's own inputs (B29's rule).

## 3. The picker (step 3)

The picker is `Runtime/UI/PartyPicker/`:

- `PartyPickerState`, `PartyPickerModel`
- `PartyPickerDriver`: the taps
- `PartyPickerStage`: the 3D models
- `PartyPickerView`: the cards, the strip and the input
- `MemberStrip`
- styles in `Resources/ffxu-party-picker.uss`

Each member the game lists gets one card, in the game's order. A card has:

- the member's posed model
- name, S.Lv, HP and MP with bars, on the remastered look

The game's cursor:

- The cursor card gets B87's outline (`PortraitOutline` shader, `BattleTargetOutline.Warm`) and an orange border.
- Refused rows are greyed exactly where the game greys them.
- In an all-target window every card the window takes is marked, and a click confirms all of them.

The models:

- Each member plays their own battle idle from B145's `ReserveIdle`.
- The idles run on `ReserveIdle.Clock`, blended between updates at any game speed and frozen while paused or under
  Esc.
- Members are phase-shifted, so they don't breathe in step.

Rendering:

- The models are staged off-world on layer 31, the way SpoilsModelStage does it.
- They draw into one supersampled MSAA canvas, one cell each, with no Unity camera. A command buffer on
  `beginContextRendering` does the drawing, with a fallback when no camera rendered.
- The canvas resolves through the outline into a single-sampled atlas that `PickerModelElement` draws.

Input:

- Keyboard and pad go to the game untouched. UI Toolkit navigation events are stopped on the picker.
- Mouse hover highlights only (`BattleTargetOutline.HoverColour`).
- A click walks the game's cursor with Up/Down taps, the shortest way including the wrap, then taps Confirm.
- The walk aborts if the player acts, the mode changes, after 4 s, or after 24 taps.
- A click on a greyed row is refused.
- The Back button and the mouse back button are the game's Cancel.

Layout and looks:

- `PickerLayout.Fit` wraps 2 to 8 cards into rows that fit the panel, from 4:3 to 21:9.
- Both looks are supported: Remastered teal glass, and Classic, which uses `.picker-classic`, the PS2 navy look.
- `--no-picker-3d` turns the models off: the cards stay and the models are not loaded.

## 4. The member strip (step 4)

`MemberStrip` is the shown member large and the others small, built from the same staged models. It lists the
members the page steps through (the non-greyed rows). A click on another member walks the game's L1/R1 there with
taps; the strip never writes the game's choice itself.

Any page opts in by returning an element from `IFieldMenuPage.StripHost`, and the strip is put first in it.
`StatusPage` returns its panel, as the example. Every other page returns null, the `FieldMenuPage` default.

## 5. Cost and loading (step 5)

Measured on x-left (the GPU box), 1280x720, devsave 52 (7 members), on the final build (round g):

- Main-thread work is per frame, minus sleeps and waits (`--picker-cost=5`).
- Render is the render thread; GPU is GPU time.
- Picker is the picker's own work inside the main-thread figure.

| State | Main-thread work mean/p95/p99 | Render mean/p95/p99 | GPU mean/p95/p99 | Picker mean/p95/p99 | GC |
|---|---|---|---|---|---|
| Menu shut (1192 frames) | 4.06 / 6.76 / 7.45 ms | 0.67 / 1.11 / 1.44 ms | 1.19 / 1.76 / 2.04 ms | 0.0001 / 0.0008 / 0.0011 ms | 177 B/frame (not the picker's) |
| Picker open, 7 members (576 frames) | 8.57 / 11.16 / 12.00 ms | 3.33 / 4.11 / 4.30 ms | 2.77 / 3.42 / 3.43 ms | 0.31 / 0.39 / 0.46 ms | 404 B/frame |

While shut, the picker's work is 0: the stage is not drawn and no state is read. The native observer makes one
mask read per update. The open figure includes the game's own menu and the field behind it, so the picker's share
is the Picker column plus the GPU stage draw (one MSAA canvas of 7 cells plus the outline pass).

Allocation while open was 792 B/frame before the cards stopped rebuilding unchanged level/HP/MP strings, and is
404 B/frame now. I have not traced the rest. Candidates are UI Toolkit's repaint of the cards and the per-update
state read; a profiler capture would settle it. It is small, and nothing grows over 20 cycles.

**First open** (the first member select after loading the save, which is worst):

| Box | Worst main-thread frame | Picker's own work in it | Frames | Draw recording | Show/present/tick |
|---|---|---|---|---|---|
| x-left 1280x720 | 28.16 ms (round f: 26.47) | 12.37 ms | 31 | 7.30 ms | 1.42 / 1.75 / 5.11 ms |
| x-boss 1024x768 | 19.23 ms | 8.21 ms | 19 | 5.16 ms | 0.88 / 0.87 / 3.27 ms |
| x-boss 1920x820 | 19.50 ms | 8.18 ms | - | - | - |

Staging is 0.00 ms at the first open. All 7 models are loaded and posed while the plain option list is up (the
mode None prefetch), one model per update, so the open itself only builds the cards and records the first
draws. The remaining first-open cost is UI Toolkit building 7 cards and the first outline/atlas draw. Later opens
reuse everything.

**20 open/close cycles** (round g, x-left):

| Kept | Before | After |
|---|---|---|
| Models | 7 | 7 |
| Live | 7 | 7 |
| Render textures | 34 | 34 |
| Game objects | 2385 | 2385 |
| Managed memory | 69968 KB | 67688 KB |

Nothing grows. Every run (d, e, f, g on both boxes) shows the same.

## 6. C# or Lua (step 6)

Everything here is C#.

- The 3D stage and the outline must be C# (the brief says so).
- The cards and the strip draw the stage's atlas cells through a custom `generateVisualContent` element, which
  B91's `api = 2` windows can't host.
- The picker's whole job is driving the game's cursor: settle and commit timing, owned taps, aborting when the
  player acts. That needs `GameHost.TapUpdates` and the per-update snapshot, which Lua mods don't get and shouldn't
  get, because mods must not drive game input.
- The text around a model is four labels whose style follows the look. Splitting them into a Lua window would put
  one card into two systems for no gain.

If B91's API grows a "custom element slot", the card text could move later. The page lanes' list pages
(Items/Abilities rows) are better Lua candidates than this.

## Members and party sizes checked

Saves (developer saves only):

- devsave 76: 3 members (Tidus, Wakka, Rikku), map 209.
- devsave 52: 7 members (Tidus, Yuna, Auron, Kimahri, Wakka, Lulu, Rikku), map 263.

Every run went through the whole `--selftest-party-picker` path, and every step passed:

- Status, Abilities, Equipment, Overdrive and Sphere Grid member selects: cards, then a click that the game confirms.
- Items › use on whom: a click on a card.
- Keyboard by the game's scan codes, a virtual keyboard device, a virtual pad, Back.
- The Status strip with L1/R1 and a strip click.
- A live look switch.
- 20 open/close cycles.

| Run | Box | Members | Screen | Result |
|---|---|---|---|---|
| d | x-boss | 3 (devsave 76) | 1280x720 (16:9) | PASS |
| e | x-boss | 7 (devsave 52) | 1920x820 (21:9) | PASS |
| f | x-left | 7 (devsave 52) | 1280x720 (16:9), with cost | PASS |
| g | x-boss | 7 (devsave 52) | 1024x768 (4:3) | PASS |
| g | x-left | 7 (devsave 52) | 1280x720, with cost, final build | PASS |

Seymour: no developer save has him in the party. His model (c008) and his row are covered by the EditMode
`PartyPickerTests` (record parsing and the model lookup by `PLAYER_MODELS`), not live. Party sizes 2 to 8 are
checked for layout in EditMode (`CardsStayInsideThePanelAtAnyShape`, from 4:3 to 21:9).

## Pictures

All under `.scratch/party-picker/pictures/` (64 files). There are 4 sets, each with 8 views, and every view has
two frames taken two frames apart (`-a`, `-b`):

- `3m-*`: 3 members, 16:9, x-boss.
- `7m-169-*`: 7 members, 1280x720, x-left (GPU box).
- `7m-219-*`: 7 members, 1920x820 (21:9), x-boss.
- `7m-43-*`: 7 members, 1024x768 (4:3), x-boss.

The 8 views are:

- `01`/`02`: Status member select, Remastered and Classic.
- `03`/`04`: the Status page with the strip.
- `05`/`06`: Abilities member select.
- `07`/`08`: Items › use on whom.

Each shows the cursor card outlined and the greyed rows. In every aspect all 7 cards fit in one row inside the
panel, and no head is cropped.

## Files changed

Relative to `ffxu-dev`: 50 files, +4588/-111, of which 24 are `.meta` files.

Native:

- `native/ffx-unity-core/src/party_picker.rs`: the observer and its tests.
- `src/abi/party_picker.rs` and `src/abi/mod.rs`.
- `src/game.rs`: the update-boundary call.
- `src/lib.rs`.
- `native/include/ffx_unity_party_picker.h`.
- `native/README.md`.

Interop: `Assets/FFXU/Interop/FfxGame.PartyPicker.cs`.

The page split:

- `Runtime/UI/FieldMenuView.cs`.
- `Runtime/UI/FieldMenu/`: `FieldMenuPage.cs`, plus `ItemsPage`, `AbilitiesPage`, `EquipmentPage`, `StatusPage`,
  `OverdrivePage`, `ConfigPage` and `HelpPage` (`.cs` each).

The picker and strip:

- `Runtime/UI/PartyPicker/`: `PartyPickerState`, `PartyPickerModel`, `PartyPickerDriver`, `PartyPickerStage`,
  `PartyPickerView` and `MemberStrip` (`.cs` each).
- `Runtime/UI/Resources/ffxu-party-picker.uss`.
- `Runtime/UI/Ui.cs`: one line, the picker view is created with the field menu.

Self-test: `Runtime/SelfTests/PartyPickerSelfTest.cs` (`--selftest-party-picker`, with `--picker-shots=` and
`--picker-cost=`).

Tests: `Tests/EditMode/FieldMenuPagesTests.cs` and `Tests/EditMode/PartyPickerTests.cs`.

Docs: `docs/dev-tools.md`.

Entry points that B152 uses, unchanged since 1f35859b:

- the FXPP record and its modes (Target = 2);
- `PartyPickerState.Read`;
- `IFieldMenuPage.StripHost`.

The `IFieldMenuPage` / `FieldMenuPage` / `MemberPage` interface is the one from fb43b6ba plus `StripHost` (a default
of null on `FieldMenuPage`, so pages that don't use it need no change).

## Tests run

- `tools/unity.sh check`: compile ok (last on eae7d7e7).
- `tools/unity.sh test EditMode "FieldMenu|PartyPicker|Formation|Portrait"`: 99/99 passed.
- Full EditMode, once, on f450df9e (after merging ffxu-dev): 2096 total, 2086 passed, 0 failed, 10 skipped (the
  known ignores). Stamp `editmode-53ea3e6d9fac603b-ac8896a139dff1e8`.
- Native: `party_picker` tests 5/5 and clippy clean (step 2).
- `--selftest-party-picker`, live: PASS in rounds d (3 members, 16:9), e (7, 21:9), f (7, 16:9, x-left with
  cost), g (7, 4:3 on x-boss; 7, 16:9 on x-left with cost). Each run checks all five member selects, Items › use
  on whom, keyboard (game scans and a virtual keyboard device), pad, mouse click, Back, the strip with L1/R1 and a
  click, a live look switch, and 20 cycles.
- `tools/xleft.sh sweep 7 15 27` on x-left with the final player: 3/3 PASS, 3 exact map/update
  matches, worst mean RGB difference 9.35/255 (within 12).

## Owner check

**Owner check: B150 party picker (Triangle menu)**

Use a save with 3 members and one with 7. In both looks (F7), at 16:9, and at 21:9 or 4:3 if you can:

1. Press Triangle, then choose Status, Abilities, Equipment, Overdrive and Sphere Grid in turn. Each shows the party
   as cards with 3D models in their battle idle:
   - The game's cursor card is outlined in orange.
   - Members the game won't take are greyed.
   - All the cards fit in the panel, and no head or weapon is cut off.
2. Move with the arrow keys and with the pad. Confirm opens the right member. Mouse hover highlights a card, and a
   click opens that member. Back and the mouse back button go back.
3. In Status, press L1/R1 (pad) or click a small model in the strip. The shown member changes, and the strip follows.
4. In Items, choose Use on an item. "On whom" shows the same cards. A click uses the item on that member, and
   greyed members refuse.
5. Open and close the menu a few times. The first open should not hitch noticeably. Switching the look with the
   menu open restyles the cards (Classic is the navy PS2 look).

Expected: the picker always agrees with the game. It never chooses for you, and a click is the same as walking
the cursor there and pressing Confirm.

## Notes for the page lanes (B151-B153 and Status/Overdrive)

Every page draws through the shared `FieldMenuPage` panel: a title, one line and a `MenuList` of rows. No page
has a details pane, help line, columns or portrait yet. The member pages (Abilities, Equipment, Status, Overdrive)
derive from `MemberPage`, which reads `Menus.CurrentPlayer` and titles "Section / Name". Only `StatusPage` returns
a `StripHost` (its panel). To add the strip to another member page, return its panel from `StripHost`; the picker
attaches the strip first in it, and L1/R1 clicks walk the game's own cursor.

- **Items** (bit 3). Has: up to 11 rows of `name ×count` with icons, from the inventory window's `First` and
  cursor. Not drawn: the Use/Arrange/Key Items tabs, the item help line, and `Save.KeyItems` (in the snapshot,
  unread). "Use on whom" is now the picker's cards.
- **Abilities** (bit 2). Has: a flat list of the member's learnt commands (`m.Commands` bits) and the party's
  shared commands, capped at 12, with no cursor or scrolling. Not drawn: the Special/Skill/White/Black sub-lists,
  MP cost, help text. The snapshot has no MP-cost or category fields yet. The cast target is now the picker's
  cards.
- **Equipment** (bit 4). Has: two rows, "Weapon <name>" and "Armour #<slot byte>" (raw, not a name). Not drawn:
  the armour name, each item's ability slots, the stat compare and the candidate list. The snapshot has no
  ability-slot data (`GearSpoil` holds Id/Used/Name only).
- **Status** (bit 6, has the strip). Has: HP/MP, the 8 stats, and AP / S.Lv / Overdrive charge. Not drawn: the
  portrait (the strip's large model stands in), an Overdrive gauge bar, the mode name, and `m.TotalAp` and
  `m.OverdriveMode` (in the snapshot). The panel itself stays teal in Classic: only the strip restyles, and the
  panel's Classic look is the page lane's.
- **Overdrive** (bit 21). Has: one row, "Charge c/max Mode <n>" (raw byte). Not drawn: the mode list with names,
  which modes the member has (`m.OverdriveModes`, in the snapshot, unread), and the per-mode learn counts (not in
  the snapshot).
- **Config** (bit 10). Has: one row per game config row with its chosen value, with the game's cursor and greyed
  disabled rows. Not drawn: the other choices per row and the per-row help.
- **Help** (bit 11). Has: one fixed line. Not drawn: the topics (no Help fields in the snapshot).

