ready d69283ef

# B152 abilities-page

**Game state.** Native `abilities.rs` reads `TkMenuCtrlAbility` at the update boundary. It is read-only and idle while the page is shut. The FXAB v1 record carries:
- `g_TkMenuItemList` rows, with MP, category and flags from `command.bin`;
- the two-column list window;
- the target window (cursor, mask, single-target flag);
- member and MP.

**Description.** From the kernel's third string, read through `UiText.KernelHelp` (hunks byte-identical to B151's). The game's help bytes are the fallback.

**Page.** Tabs, a two-column list with MP on each row and greyed rows, a detail pane with the description and "Not enough MP", and member MP. Both looks; fits 4:3 to 21:9 and scrolls with the cursor.

Input is keyboard, pad, mouse and wheel through a tap-then-Confirm driver with B102's commit gate. L1/R1 and member clicks use B150's strip. Use opens B150's target cards (FXPP mode 2). Aeon targets keep the page's own list.

**Merged.** party-picker 1f35859b (7c8c1ec4), then the landed B150/B151/B153/B149 through ffxu-dev, last at 4b4d2ac4. No edits to B150's files. Shared lines against ffxu-dev:
- `game.rs`: +3;
- `ffx_unity.h`: +1;
- `formation.rs`: 2 helpers made `pub(crate)`.

**Cases** (live self-test, all PASS):
- devsave 3: no abilities, and the page says so;
- devsave 100 at 1024x768: 7 members, 18-row list;
- devsave 12 with `--abilities-hurt-battle`: Cure on hurt Lulu, HP 286→380, MP 84→80. A full-HP target is refused. Run at 1280x720, 2520x1080 and 1861x1024.

Not enough MP is covered in EditMode. Pictures: `.scratch/abilities-page/live/`.

**Cost** (x-left exclusive; work only):
- page open: 0.0044 ms mean, 0.014 ms p99;
- page shut: 0;
- B150's picker while open: 2.43 ms mean, 3.45 ms p99. It is almost all of the open-page cost.

**Tests:**
- native 371/0, `nm -D` ok;
- check ok;
- EditMode `FieldMenu|AbilitiesPage|Kernel|PartyPicker|ItemsPage|EquipmentPage` 105/0;
- full EditMode 2184/0;
- sweep 7 15 27: 3/3 exact.

Files: `abilities.rs`, `ffx_unity_abilities.h`, `FfxGame.Abilities.cs`, `FieldMenu/Abilities*.cs`, `ffxu-abilities.uss`, the self-test and the tests.

**Owner check:** "Triangle › Abilities: pick a member. Tabs, MP and greyed spells show with the game's descriptions. L1/R1 or the strip switches members. Cure a hurt member: the cards open, HP rises and MP drops. A full-HP member is refused. Try 4:3, 21:9 and F7."

**Note:** Japanese member names draw oddly through the shared `text.Member` path.
