ready d69283ef

# B152 abilities-page

**Game state.** The native module `abilities.rs` reads `TkMenuCtrlAbility` at the update boundary. It is read-only, takes no lock and allocates nothing while the page is shut. The record is FXAB v1, 1232 bytes, built from:
- `g_TkMenuItemList` rows: id, usable flag, MP, category and command flags from `command.bin`;
- the two-column list window: cursor, column, top line, lines;
- the target window: cursor, mask, single-target flag, aeons;
- member, MP and the player list.

**Description.** The description is the kernel's third string. It is read through `UiText.KernelHelp`, with hunks byte-identical to B151's. The game's help bytes are the fallback.

**Page.** The page shows:
- category tabs with counts;
- a two-column list with MP on each row; rows the game marks unusable are greyed;
- a detail pane (name, category, MP, description, "Battle only" or "Not enough MP");
- member MP;
- a footer.

Both looks; the list fits from 4:3 to 21:9 and scrolls around the cursor. Input is keyboard, pad, mouse and wheel, via a tap-then-Confirm driver with B102's settle/commit gate. L1/R1 and member clicks use B150's strip. Use opens B150's target cards (FXPP mode 2). Aeon targets keep the page's own list.

**Merged:** party-picker 1f35859b (7c8c1ec4), then landed B150 and B151/B153/B149 through ffxu-dev, last at 4b4d2ac4. No edits to B150's files. Against ffxu-dev the lane touches only `game.rs` (+3 lines: reset/observe and a comment), `ffx_unity.h` (+1 include), `formation.rs` (2 helpers made `pub(crate)`) and an import test.

**Cases (live self-test, PASS):**
- devsave 3: no abilities, says so;
- devsave 100 at 1024x768: 7 members, 18-row list, strip, cards;
- devsave 12 with `--abilities-hurt-battle`: Cure on hurt Lulu, HP 286→380, MP 84→80; a full-HP target is refused at 1280x720, 2520x1080 and 1861x1024;
- not enough MP: covered in EditMode.

Pictures are in `.scratch/abilities-page/live/` (d12, d100-4x3, d12-21x9).

**Cost** (x-left exclusive; work only, gaps excluded):
- page open: 0.0044 ms mean, 0.014 ms p99;
- page shut: 0.0000 ms;
- B150's picker while open: 2.43 ms mean, 3.45 ms p99. It owns nearly all of the open-page cost.

**Tests:**
- native 371/0, `nm -D` ok;
- unity check ok;
- EditMode `FieldMenu|AbilitiesPage|Kernel|PartyPicker|ItemsPage|EquipmentPage` 105/0;
- full EditMode 2184/0/10 skipped;
- sweep 7 15 27: 3/3 exact.

**Files:**
- native: `abilities.rs`, `abi/abilities.rs`, `ffx_unity_abilities.h`;
- interop: `FfxGame.Abilities.cs`;
- UI: `FieldMenu/Abilities{State,Model,Driver,Page}.cs`, `ffxu-abilities.uss`;
- `AbilitiesPageSelfTest.cs`, `AbilitiesPageTests.cs`.

**Owner check:** "Triangle › Abilities: pick a member (cards). Tabs, MP and greyed spells show with the game's descriptions. L1/R1 or the strip switches members. Use Cure on a hurt member: the cards open, HP rises and MP drops. A full-HP member is refused. Try 4:3 and 21:9, and F7."

**Notes:**
- Japanese member names draw oddly through the shared `text.Member` path.
- B150 cards overflowed at 1280x720 with 5 members on 1f35859b; this is not seen on landed B150.
