# B150 party-picker: choose a party member in the Triangle menu by their posed 3D model

Owner (2026-12-08 18:4x), about the Triangle (field) menu: "abilities is a bit useless because i think you have to
select a character first, then you get the list of abilities"; "with choosing characters, it would be really cool if
we could have them as 3d models in the menu rendered with poses so we can select them that way, similar to how we
select things in battle"; "equip is similar in that there's a hidden character select menu then you get a very basic
UI"; "do the character selector for the party members first, then each of the other menu pages that are rather basic
can get an agent to go over them and fix them up to be fully featured." In `docs/lanes/BACKLOG.md` ("Triangle menu
pages").

This lane is the first of that set. The page lanes (Items, Abilities, Equipment, Status, Overdrive; B151+) start
when this lands, in parallel, so step 1 below matters as much as the picker.

## What is known

- FFXU draws the field menu in `Runtime/UI/FieldMenuView.cs` (169 lines). The game's `Menus.MainMask` bit picks the
  section (3 Items, 2 Abilities, 4 Equipment, 6 Status, 21 Overdrive, 19 Sphere Grid, 10 Config, 11 Help, 5
  Formation: B117 `UI/Formation/`). For Abilities/Equipment/Status/Overdrive it shows `Menus.CurrentPlayer`'s data
  as plain text rows. **The game's own character select is never drawn**: the player moves the game's cursor
  blind, then confirms. That is the "hidden character select".
- B117 `formation` (`UI/Formation/FormationDriver|Model|State|View.cs`, brief `docs/lanes/briefs/B117-formation.md`)
  is the model for driving a game menu: read its state from memory, draw it, and make every change through the
  game's inputs (taps), never by writing game state (B29's rule in `docs/lanes/RULES.md`). Clicks walk the game's
  cursor with taps and then confirm; hover highlights but never picks; Back does what the game's Back does.
- Battle 3D portraits: `UI/Battle/BattlePortraits.cs` renders staged character models into cells of one texture,
  drawn by `UI/Battle/PortraitElement.cs`; B87 `portrait-outline` outlines the aimed one. B145 `reserve-pose`
  (in review now, `lane/reserve-pose`) adds `Runtime/ReserveIdle.cs` and a native export
  `ffxu_classic_motion_clip`: a character's own battle idle clip read from the archive at run time, played on a
  staged model, blended between game updates. Merge `ffxu-dev` once B145 lands (the lead will tell you); until then
  read `lane/reserve-pose` to plan against it. B107 `drops-3d` (`.scratch/landed/drops-3d/`) also draws 3D models
  into a UI tray.
- Outside battle only the drawn field actors are loaded and posed; the other party members have no model in the
  scene. Owner rule (memory "all 3D animation smooth"): every animated mesh is blended between updates.

## Do

1. **Split `FieldMenuView` into one class per page** (Items, Abilities, Equipment, Status, Overdrive, Config, Help;
   Formation and the Sphere Grid already have their own), each in its own file under `Runtime/UI/FieldMenu/`, with
   one small shared interface (show/hide, render from the snapshot, the rows' input). Behaviour unchanged: the same
   rows as today. Commit this first, on its own, so the page lanes can start from it.
2. **Find the game's character-select state** for every section that asks for a member (Abilities, Equipment,
   Status, Overdrive, the Sphere Grid, Items' "use on whom", and any other you find: fix the class): which window,
   its cursor, the rows' members and order, who is greyed (not in the party yet, or can't be chosen), and how
   L1/R1 (or the PC keys) switch members inside a page. From the game's memory (ffx-rust, ff33 notes: read-only
   references). Add what's missing to the snapshot (native read, ABI, `GameStateApi`), read once per update.
3. **The party picker.** While the game is in a character select, draw every member it lists as a posed 3D model
   (their battle idle from B145's `ReserveIdle`, or a field idle if better, animated and blended, at any game
   speed, still while paused), side by side with name, level, HP/MP, the game's cursor marked the way battle marks
   its aimed target (B87's outline, or the same look), greyed members as the game greys them. Keyboard and pad move
   the game's cursor; the mouse hovers (highlight only) and clicks (walk the game's cursor with taps, then
   confirm); Back as the game does. Both looks; 4:3 to 21:9; 2 to 7 members (and Seymour as a guest if a save has
   him).
4. **A compact member strip** that pages can embed (the current member large, the others small; clicking one
   switches member through the game's own L1/R1), built on the same models. Show it on the Status page as the
   example; the page lanes wire it into the rest.
5. **Cost and loading.** Load each member's model and clip once (off the main thread where you can); the first open
   must not hitch (measure its main-thread work); nothing is posed or rendered while the picker and strip are shut;
   20 opens/closes grow nothing.
6. **Lua?** If any part fits B91's `api = 2` windows (the text around the models, say), say in the REPORT why you
   chose C# or Lua. 3D posing stays C#.

## Checks

- EditMode: the page split (each page builds the same rows as before from a fixed snapshot), the picker's rules
  (row order, greying, taps from the game's cursor to a clicked member, a click becoming the game's
  move-and-confirm), the strip's L1/R1 taps. `tools/unity.sh check`; `tools/unity.sh test EditMode
  "FieldMenu|PartyPicker|Formation|Portrait"` plus filters for code you touch; full EditMode once if you change
  `StateView3D` or the portraits.
- Live (x-boss hidden, x-left for pictures; developer saves with 3 and 7 members, `docs/dev-tools.md`): open
  Triangle › Abilities, Equipment, Status, Overdrive, Sphere Grid, and Items › use, and pick a member with the keyboard,
  the pad and the mouse; Back from each; pictures in both looks and two frames apart (shows the idles move), under
  `.scratch/party-picker/` (never in the repo). The member the game opens the page for (`Menus.CurrentPlayer`)
  matches the one picked. A self-test (`--selftest-party-picker`) that does this.
- Cost with the picker open (main-thread work, render, GPU: mean, p95/p99) and first-open main-thread work; 0 when
  shut. `tools/xleft.sh sweep 7 15 27` stays exact.

## When done

`.scratch/party-picker/REPORT.md`, first line `ready <sha>` (or `blocked <sha>`): the page split (files, the
interface), the game's character-select state and where it's read, the picker and strip, the members and party
sizes checked, pictures, cost, files changed, tests run, owner-check text, and notes for the page lanes (what each
page has today, and what the game's page holds that FFXU doesn't draw yet).
