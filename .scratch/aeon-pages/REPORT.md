ready 4190c09b

# B211 aeon-pages: REPORT

Lane branch `lane/aeon-pages`, head `4190c09b`: code `66dfd0ec` plus a clean merge of ffxu-dev `e82d6f67` (B210
pyre-gpu, PyreSmoke and docs only; `tools/unity.sh check` compile ok after it). The live runs, sweep and tests below ran
on `66dfd0ec`. This file is committed on top of that head.

## State read and where

- Native reader `native/ffx-unity-core/src/extra_menus.rs`. It is a read-only observer at the update boundary that
  runs only while slot 7 (Aeons), 9 (Customize) or 0x16 (Tutorial) is in `g_TkMenuMainActiveMask`; otherwise it does no
  work and makes no allocations. The FXXM v2 record (`ffx_unity_extra_menus.h`, `ExtraMenusState.cs`) carries:
  - Aeons: the roster `g_TkMenuSummons` (`0x01841c38`; count `0x01841c50`; pos `0x01841c54`); the command kinds
    (`0x0186a5b0`; count `0x0186a5fc`); the sub-command cursor (`0x023cc128`); the status, growth and stat windows
    (`0x0186a5a4/a8/ac`); the growth rows from `g_TkMenuItemList` with item and count from the growth table; the ten
    stat rows (`0x00c5a608 + 0x1c k`) with value, limit, price and owned count; GrowMask `0x0186a600` and item mask
    `0x0186a604`; the aeon's commands, Overdrives and gauge from the save; its model id.
  - Customize: the gear list window `0x0186aa30` over the ids at `[0x0186aa38]` (count `0x0186aa3c`), each piece's
    abilities, slots, flags and wearer, then the ability list `0x0186aa34` (ability, item, count, owned, row kind
    0xb usable .. 0x10).
  - The game's yes/no or notice dialog (present, choices, cursor), the help line, and the tutorial flag.
- Game rules the pages follow, read from the decompiled menu code:
  - `TkMenuCtrlSummon` state 13 refuses the growth row (kind 1) for aeon id > 13 (Yojimbo 14, Cindy/Sandy/Mindy
    15-17). `ExtraMenusState.CommandRefused`.
  - Customize's gear click goes through `MenuEquip_IsSelectable(id, 0)`. It refuses record flag 2, flags 4 and 8
    (celestial weapons) and a piece with no empty slot, and answers with the game's notice (KaizouState 4).
    `ExtraMenusRowExt.CustomizeRefused`.

## Pages and inputs

- Aeons page (`AeonsPage.cs`):
  - the aeon's posed 3D model, large, in a tile (`aeon_preview`); when the model export is missing the tile shows the
    aeon's initial instead (`TileKind` "initial");
  - name, Overdrive gauge, ten stats, special attacks and Overdrives;
  - Status / Abilities / Attributes tabs, shown when the game offers more than one view;
  - Attributes lists each stat with value/limit and its sphere/item cost. A stat the aeon can't grow (GrowMask) is
    greyed. The game's own yes/no ("Raise Agility by 99?") is drawn over the page;
  - Abilities lists each ability with item, count and Have N, with "Short" when the party lacks enough;
  - an Abilities tab the game refuses (Yojimbo, Magus Sisters) is greyed (`xm-tab-refused`) and its click does nothing.
- Customize page (`CustomizePage.cs`):
  - gear rows show ability dots, empty slots and the wearer;
  - a piece the game won't customise is greyed. Its click still goes to the game, which shows its own "Cannot
    customize." notice;
  - the piece card lists its abilities and empty slots;
  - the ability list shows item × count, the owned count and Short;
  - the hovered or cursor ability shows cost and Have N · enough, plus the B80 compare pane (Now / After).
- Inputs (`ExtraMenusDriver.cs`):
  - keyboard, pad and the mouse's Back all go through the game's own cursor and confirm taps;
  - a click on a row or tab sets a goal, and the driver walks the game's cursor there and confirms;
  - the wheel scrolls; hover only highlights and never taps;
  - Back is the game's Back;
  - the driver clears on a block, a player input, after 5 s or after 80 taps;
  - a tab's goal is kept until its view opens, and a dropped Confirm is re-sent up to 3 times (`MaxConfirms`). That
    fixed a stalled Abilities click; a refused tab no longer loops.
- Lua API 8 (`ModHost.Api8.cs`): `ffxu.menus.extra()` is read-only and returns nil unless a page is open.
  - Fields: slot, tutorial, focus, cursor, update, rows, aeon, roster, piece and dialog.
  - New in this round: `aeon.can_learn` and gear rows' `customizable`, the same rules the pages grey.
  - An API 7 mod has no `ffxu.menus`. Documented in docs/modding.md; the self-test is documented in docs/dev-tools.md.

## Cases checked (x-boss hidden player, developer saves only)

| Case | Size / lang | Result |
|---|---|---|
| devsave 109 (10 aeons incl. Yojimbo, Magus Sisters; Customize) | 1920×1080 EN | PASS aeons=10 readback=10 customize=True (also on the final build) |
| devsave 109 | 1440×1080 (4:3) JP | PASS aeons=10 readback=10 customize=True |
| devsave 109 | 2560×1080 (21:9) EN | PASS aeons=10 readback=10 customize=True |
| devsave 47 (3 aeons, no Attributes/Abilities/Customize yet) | 1920×1080 EN | PASS aeons=3 readback=3 |
| devsave 49 (3 aeons) | 1920×1080 EN | PASS aeons=3 readback=3 (Abilities 30 rows) |
| devsave 82 (5 aeons, Customize) | 1920×1080 EN | first run FAIL "hover did not highlight roster row 0" (the self-test read once after a fixed 8 updates); after 66dfd0ec PASS aeons=5 readback=5 customize=True |
| Aeons tutorial play / skip (devsave 47) | 1920×1080 | PASS / PASS, STATE hash 6659f7214a7f both |
| Customize tutorial play (devsave 49, map 0x87 worker 29) | 1920×1080 | PASS, STATE hash a4cd430e9aa5 |

- Tutorial STATE hashes equal B196's review table (`6659f7214a7f` Aeons, `a4cd430e9aa5` Customize). The brief's
  `4da6a3183c57` / `e36de2ecc90f` come from B196's REPORT, before its review added mainCursor and gear fields to STATE.
- Every case runs both looks (Remastered and Classic, live switch).
- Readback: every aeon's stats, commands, Overdrives and model id as drawn are checked against the record and the
  save. The gear piece and its abilities are read back after the yes/no answered No, and are unchanged.
- Refusals checked live:
  - Yojimbo/Mindy's Abilities click does nothing;
  - the first refused gear piece brings the game's notice, answered OK, back to the gear list;
  - then Serum Ring opens 63 abilities.
- Hover never moves the game's cursor (pos and ctrl unchanged).
- `tools/xleft.sh sweep 7 15 27` (x-left, player 66dfd0ec): 3/3 PASS, 3 exact map/update matches, mean RGB 9.334 /
  6.897 / 6.681.

## Pictures

`.scratch/aeon-pages/pictures/<case>/`, 138 MB, not in git:
- d109-en, d109-jp43 and d109-219 have 28 each: both looks of aeons, attributes, abilities, customize, the refused
  notice, both yes/no dialogs, compare, and every aeon `aeon-NN-<name>.png`;
- d47-en, d49-en and d82-en;
- 60 tutorial pictures each for tut47-play, tut47-skip and tut49-play.

Looked at: `aeon-06-yojimbo` (Abilities tab greyed), `customize-refused-remastered` (celestial weapons and the full
Taming Sword greyed, "Cannot customize." notice), `customize-abilities-classic` 4:3 JP (compare pane, Short rows),
`attributes-yesno-remastered` 21:9 (Mindy, Abilities greyed, "Raise Agility by 99?").

## Cost (x-boss hidden, devsave 109, `--aeon-cost=3`, 1920×1080)

| Window | Main-thread work mean / p95 / p99 | Render thread mean | GPU mean / p95 | Pages (render) mean / p95 / p99 | GC |
|---|---|---|---|---|---|
| Field, pages shut | 1.75 / 3.38 / 11.05 ms | 0.54 ms | 1.16 / 1.59 ms | 0 calls, 0.0000 ms | 167 B/frame |
| Aeons open | 3.38 / 4.69 / 5.43 ms | 0.62 ms | 1.61 / 2.26 ms | 0.0146 / 0.0454 / 0.0555 ms | 175 B/frame |
| Customize open | 3.16 / 4.35 / 5.06 ms | 0.58 ms | 1.56 / 2.22 ms | 0.0095 / 0.0406 / 0.0490 ms | 174 B/frame |

- With the pages shut they cost 0: no calls and no reads.
- With a page open, its own work is 0.01-0.015 ms mean. The rest of the main-thread rise is the game's own menu plus
  the posed aeon model.
- These are main-thread work figures, not time between frames.

## Files changed (vs ffxu-dev)

- Native:
  - `native/ffx-unity-core/src/extra_menus.rs`: FXXM v2 aeon and gear fields, yes/no;
  - `native/include/ffx_unity_extra_menus.h`;
  - `aeon_preview.rs`.
- Interop: `FfxGame.ExtraMenus.cs`.
- UI, under `Runtime/UI/FieldMenu/`:
  - new: `AeonsPage.cs`, `CustomizePage.cs`, `ExtraStyledPage.cs`, `ExtraMenusDriver.cs`, `ExtraMenusModel.cs`;
  - changed: `ExtraMenusState.cs`, `ExtraMenuPages.cs` (now the fallback frame only), `EquipmentPage.cs`;
  - also `FieldMenuView.cs` and `Resources/ffxu-aeon-pages.uss`.
- Modding: `ModHost.Api8.cs` (new), `ModHost.cs`, `ModManifest.cs` (API 8), `ModRuntime.cs`.
- Self-tests: `AeonPagesSelfTest.cs` (new; `--selftest-aeon-pages`); `TutorialSelfTest.cs` (render cost hook).
- Tests: `AeonsPageTests.cs` (new, 17 tests), `ModdingTests.cs`, `TutorialPagesTests.cs`.
- Docs: `docs/modding.md` (API 8, `can_learn`, `customizable`), `docs/dev-tools.md` (`--selftest-aeon-pages`).

## Tests with numbers

- `tools/unity.sh check`: FFXU compile ok.
- `tools/unity.sh test EditMode "FieldMenu|ExtraMenu|AeonsPage|CustomizePage|Modding|GearCompare"`: 182 total, 181
  passed, 1 failed. The one failure was `ModdingTests.Api6AModReplacesItsOwnRegistrationUnderTheSameId`, the known
  100 ms load-budget timing flake. The rerun `test EditMode Modding` gave 106/106 passed, including
  `Api8ReadsTheAeonsAndCustomizeRecordReadOnlyAndAnApi7ModHasNoMenus`.
- Native `clippy`, `build linux`, `install-unity linux`, `test`: OK, 523 passed / 0 failed / 4 ignored, 0 warnings.
- Live `--selftest-aeon-pages`: 6 cases plus 2 final reruns PASS (table above), 3 tutorial runs PASS, sweep 3/3 exact.

## Owner-check text

**Aeons and Customize pages (B211).** Open Triangle › Aeons on a save with several aeons. Check:
- each aeon's 3D model is drawn large, with its stats, special attacks and Overdrive;
- L1/R1, a click or the arrows change the aeon;
- the Status / Abilities / Attributes tabs open by click or Confirm;
- Attributes shows each stat's sphere and count, and stats the aeon can't raise are grey;
- choosing one asks the game's own "Raise … by …?";
- for Yojimbo and the Magus Sisters the Abilities tab is grey and does nothing.

Then Triangle › Customize. Check:
- grey pieces (celestial weapons, full pieces) answer "Cannot customize.";
- another piece lists the abilities it can take, with item, count, Have N and "Short";
- hovering one shows the Now / After compare;
- hover only highlights; the wheel scrolls; Back leaves as the game's.

Try both looks (F7), a 4:3 and an ultrawide window, and Japanese.
