# B211 aeon-pages: Triangle › Aeons and Customize, proper pages

B196 `aeon-tutorial` follow-up 2 (`docs/lanes/BACKLOG.md`, "Aeon tutorial blank, make it skippable"). B196 added a
native reader of the Aeons and Customize menu state (`native/.../extra_menus.rs`, `ExtraMenusState.cs`) and two
plain text pages (`Runtime/UI/FieldMenu/ExtraMenuPages.cs`: `AeonsPage`, `CustomizePage`). The other Triangle pages
(Items B151, Abilities B152, Equipment B153, Status B162, party picker B150) are styled pages. These two should match
them.

## Start from

`tools/wt.sh new aeon-pages`. Your files are `ExtraMenuPages.cs` and `ExtraMenusState.cs` plus new files of your own
(e.g. `AeonsPage.cs`, `CustomizePage.cs`, a model and a driver, as Equipment does). Keep edits to shared files
(`FieldMenuView.cs`, `FieldMenuPage.cs`, `MemberPage`, the native reader) small and say so in the report.

## What is known

- Evidence from B196: `/data/projects/ffx-unity/.scratch/landed/aeon-tutorial/` (REPORT.md, REVIEW.md, pictures).
- Developer saves: **47** (djyt01, reaches Belgemine: Aeons tutorial in genk00), **49** (genk13, Customize tutorial
  in guad00), **82** (nagi00, story 2400). Later developer saves reach more aeons; find the one with the most.
- Pages to copy for style and inputs: `EquipmentPage.cs` / `EquipmentDriver.cs` / `EquipmentPreview.cs` (B153), the
  B80 compare pane (`Runtime/UI/Battle/GearComparePane.cs`), B150 posed models (`UI/PartyPicker/PartyPickerStage.cs`).
- Rules: B29 (FFXU never writes the party, aeons or inventory; every change is the game's inputs while its menu is
  up), B117 `formation` / B102 `shop` / B153 for driving a game menu (clicks walk the game's cursor with taps then
  confirm; hover never acts; Back as the game does).

## Do

1. **Aeons page** (the B150/B153 style):
   - the aeon list with each aeon's posed 3D model, large, beside its stats (HP, MP, Strength, …), its commands, and
     its Overdrive;
   - the Abilities / Attributes / Status views the game has, from the game's state;
   - Attributes (`MenuSummon_GrowInfo`): the highlighted stat's sphere and cost, rows the aeon can't grow greyed
     (B196's `GrowMask`). Give the aeon models a fallback when an export is missing.
2. **Customize page:**
   - the gear list with each piece's name, abilities and empty slots;
   - choosing a piece shows the abilities it can take, the item and count each costs, and whether you have enough;
   - reuse the B80 compare pane to show the change.
3. **Inputs:**
   - keyboard, pad and mouse: click a row, scroll with the wheel, and hover highlights only;
   - all through the game's own cursor and confirm;
   - Back works as the game does.
4. **Lua access:** expose `ExtraMenusState` read-only to the mod API (as B91 `lua-api-2` did for the other pages, see
   `Runtime/Modding/ModHost.Api*.cs`), with a test.
5. **General check:**
   - every aeon a developer save reaches, both looks, 4:3 to 21:9, English and Japanese;
   - the tutorials still play and skip as B196 left them;
   - after closing, the game's own aeon stats and gear read back as drawn.

## Checks

- EditMode:
  - rows from a fixed snapshot;
  - taps from a cursor to a clicked row;
  - the Lua binding.
- Compile and test: `tools/unity.sh check`, then
  `tools/unity.sh test EditMode "FieldMenu|ExtraMenu|AeonsPage|CustomizePage|Modding|GearCompare"`.
- Native: if you touch it, run `tools/native.sh clippy`, then `build`, `install` and `test`.
- Live:
  - x-boss hidden, or x-left for pictures. Run the general check with keyboard and mouse.
  - Pictures in both looks go under `.scratch/aeon-pages/`.
  - Add a self-test (`--selftest-aeon-pages`).
  - `tools/xleft.sh sweep 7 15 27` stays exact.
- Cost: measure it while the page is open, and confirm it is 0 while shut.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/aeon-pages`).
    Headless runs are already muted. `--exclusive` runs at most 300 s.
  - Developer saves only (`--devsave=N`). Never use an owner save and never open `~/.config/unity3d/`. Never touch
    windows on this machine's desktop.
  - While ffx-multiplayer holds x-boss, one FFXU player runs there at a time; use x-left then.
- **Processes:** never `pgrep -f` or `pkill -f`. Stop only the PIDs you recorded.
- **Game data:** nothing derived from the game goes into git; pictures stay in `.scratch/`. The game folder,
  `upstream/` and ffx-rust are read-only. No GPL/LGPL code.
- **The machine:** one Unity job at a time; check `free -g` first and wait while under 10 GB. Code must be
  IL2CPP-safe. `tools/unity.sh` takes one machine-wide lock: never launch or close the Unity editor directly.
- **Commits:**
  - Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
    `unity/FFXUnity/Packages/`.
  - Then git add, `python3 -I tools/check-privacy.py`, and commit, with no attribution.
  - Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background, wait on their exact PID, and keep working. Don't end
  your turn to wait.

## When done

1. Write `.scratch/aeon-pages/REPORT.md`:
   - line 1: `ready <sha>` (or `blocked <sha>`);
   - then:
     - the state read and where;
     - the pages and inputs;
     - the cases checked;
     - the pictures;
     - the cost;
     - the files changed;
     - the tests with numbers;
     - the owner-check text.
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes: `tools/xleft.sh --host x-left clean --all`, then `--host x-boss`.
4. Stop.
