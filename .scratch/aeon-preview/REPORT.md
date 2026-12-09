ready f348d7f2

# B189 aeon-preview: status preview card beside the Summon list

Owner (2026-12-10, mihn02): "when summoning an aeon, we need to show a status preview for them (HP, MP,
overdrive, etc)". Branch `lane/aeon-preview`, merged with ffxu-dev at f348d7f2.

## What was missing and what it does now

FFXU's battle menu drew the Summon list as plain rows. Nothing said what state an aeon was in before you called it.
The game keeps all of it in the aeons' battle actors (8..17, filled by MsSetRamChrData at the battle's start), and the
two command lists are in STATUS_ROM. FFXU just never read them.

Now a card sits beside the command window while a Summon (or Grand Summon) list is open. It shows the aeon under the
game's cursor, or under the mouse:
- name and portrait: the live battle portrait when the aeon is on the field, else its own model turning;
- HP and MP, current and max, each with a bar;
- the Overdrive gauge, current and full;
- all eight stats under the game's own labels;
- Commands and Overdrive under the game's own captions.

Overdrive mode is not shown: the record carries it (+0x5bb), but the game names no modes for aeons.

## Changes (file:line)

- Native read, read-only and bounds-checked:
  - `native/ffx-unity-core/src/aeon_preview.rs`: `summon_cells` :99 (every used cell must be 8..17),
    `read` :188 (its own Overlay, nothing written), `encode` :236 ("FXAE").
  - `battle.rs` reads it only while a summon list is open.
  - `abi/battle.rs` `ffxu_battle_aeons`; header `native/include/ffx_unity_battle.h` documents the layout.
- C#:
  - `Runtime/UI/Battle/AeonPreviewModel.cs` `Parse` :69: refuses a short or lying buffer. It changes `Version` only
    when values change, not on a new update number alone.
  - `Runtime/UI/Battle/AeonPreviewPane.cs`:
    - `CardCell` :133: hover first, then cursor.
    - `AeonAt` :136.
    - `Hide` :148: releases the model only when the list closes.
    - `Fill` :189: texts set only on change.
    - `Avatar` :248 and `Tick` :280: the model turns every frame.
    - `Place` :301: `GearPlacement.Fit`; hidden when nothing fits.
  - `Resources/ffxu-aeon-preview.uss`: both looks; `.ap-classic` is the game's navy window.
  - `BattleData.cs` :53 reads FXAE only while `SummonListOpen` :111 is true.
  - `BattleMenuView.cs`: renders/hides at :447-448, ticks at :1381.
- Checks: `AeonPreviewSelfTest.cs` (`--selftest-aeon-preview`), `Tests/EditMode/AeonPreviewTests.cs` (8 tests),
  `docs/dev-tools.md` section.

## Review (Opus, high): `.scratch/aeon-preview/REVIEW.md`, verdict "fix first"

Fixed in d6f2f052:
1. **major**: the turning model advanced only on menu redraws (30 Hz, half speed at 60 fps). It now ticks every frame
   from `BattleMenuView.Place()` (`AeonPreviewPane.Tick` :280).
2. **major**: with no fitting place, the card stayed visible at its last spot, which could be over the turn order.
   `Place` now hides it (`AeonPreviewPane.cs`:314). The gear pane had the same code; fixed the same way
   (`GearComparePane.cs`:141).
3. minor: `SetModel` allocated on every redraw. Now called only when the aeon's model changes (:271).
4. minor: a blank cell or pending hover freed the model's texture. Now freed only when the list closes
   (`BattleMenuView.cs`:448).
6. minor: `SummonListOpen` had stolen `Name()`'s doc comment. Moved.
7. minor: C# and native disagreed on a mixed list. C# now checks every cell, like native. Test added.
8. test honesty: the self-test's second comparison is renamed to say what it reads (the field save record).

Left as follow-ups:
- 5: the native side rereads the STATUS_ROM lists on every update while the list is open. Measured cost is small; see
  Cost below.
- The game's own Aeons screen: see "Matching the game's aeon screen" below.

## Matching the game's aeon screen (brief item 3)

The game's aeon status screen (Triangle › Aeons, MenuSummon_*) is a Flash screen that FFXU does not draw yet. The
self-test opens it and pictures it (`shots/rem1080-game-0[1-5]-*.png`, `shots/cla1080-game-*`), but they show only
the blurred backdrop. So the brief's picture comparison cannot be made against that screen in this build.

What is checked instead, on every card (9 per run, 5 runs):
- HP/MP maxima, the full gauge and all 8 stats against the save's party records for that aeon. That is the data the
  game's aeon screen draws. It is parsed separately from the native actor read, so it catches wrong offsets or stat
  order.
- Current HP/MP/gauge too, when the aeon is not in the battle.

All 6 of devsave 95's aeons match in every run. For example (rem1080-card.txt):
- Valefor: HP 2225/2225, MP 71/71, OD 20/20, stats 45 66 64 69 34 17 42 20.
- Yojimbo: MP 0/0, commands Daigoro, Kozuka, Wakizashi, Zanmato; Overdrive "—".

Not checked automatically: names, command lists and captions. These are judged from the pictures only.

## Pictures (`.scratch/aeon-preview/shots/`)

"Before" is the plain Summon list with no card (pre-lane build). "After":
- Remastered 16:9 1920x1080: `rem1080-01-key-Valefor.png` … `rem1080-06-key-Yojimbo.png`, hover
  `rem1080-07..09-hover-*.png`.
- Classic 16:9: `cla1080-*.png`.
- Remastered 21:9 2520x1080: `rem2520-*.png`.
- Small 1280x720: `rem720-*.png` and `cla720-*.png`.
- Each run's numbers: `*-card.txt`.
- After the review fixes, on the merged build f348d7f2:
  - `fix-rem1080-01..09-*.png` (Remastered 1920x1080).
  - `fix-cla720-01..09-*.png` (Classic 1280x720).
  - `fix-rem1080-game-0[1-5]-*.png` (the game's Aeons screen, backdrop only).

## Checks

All on the merged tree (f348d7f2) unless marked:
- `tools/unity.sh check`: FFXU compile ok.
- `tools/unity.sh test EditMode "Battle|Summon|Aeon|Hud|Gear"`: 254/254 passed, 0 failed (`.scratch/unity-EditMode.e1JYmu1F.xml`).
  Before the merge, with the review fixes: 240/240. Before the review: 224/224 (`Battle|Summon|Aeon|Hud`). It includes
  the 8 AeonPreviewTests.
- Native:
  - `tools/native.sh clippy`: clean.
  - Build and install: built at d6f2f052; the merge changes no native code beyond the conflict hunks.
  - `tools/native.sh test`: 459 passed, 0 failed, 3 ignored. "game-gated tests ran with the game (0 skipped)".
- `tools/unity.sh build linux64`: Succeeded (0 errors).
- Live x-boss battles, devsave 95, `--battle=34,0,0 --party=01000405ff020306`, Yuna's 6 aeons:
  - Each card must match the game's records and must not overlap the command window, help box, party panel or turn
    order. Each run walks 6 aeons by key, then 3 by mouse hover.
  - Final build, after the fixes: `PASS (9 card(s) (6 aeons by key, 3 by hover) match the game ...)`
    - Remastered 1920x1080, with cost.
    - Classic 1280x720.
    - Log scan: 0 exception/error lines.
  - Before the fixes (5d373c89/10495a0e): the same PASS in all five runs:
    - Remastered 1920x1080 and 2520x1080 (21:9);
    - Classic 1920x1080;
    - Remastered and Classic 1280x720.
    - Placement "beside" in every one.
- `tools/xleft.sh sweep 7 15 27` (x-left, final build): 3/3 self-checks PASS, 3 exact map/update matches, 3/3 within
  12/255. Median / worst mean RGB difference: 6.893 / 9.248 (save 7 9.248, 15 6.893, 27 6.667). Before the review
  fixes: 3/3, 6.897 / 9.354.

## Cost (x-boss, Vulkan, Summon list open, card shown vs card off, 239-240 frames each)

| look | render mean / p95 (ms) | GPU mean / p95 (ms) | card's own code |
|---|---|---|---|
| Remastered 1920x1080 | 0.82 / 1.05 vs 0.80 / 1.05 | 1.28 / 1.87 vs 1.36 / 1.92 | 0.0670 ms/frame |
| Classic 1920x1080 | 0.66 / 0.86 vs 0.66 / 0.84 | 0.91 / 1.53 vs 0.86 / 1.46 | 0.0688 ms/frame |

- Main-thread work: the frame recorder reads 0.00 / 0.00 on this headless box in both states, so it shows nothing.
  The card's own timed code is 0.067-0.069 ms a frame. That includes the native FXAE copy and the parse.
- Text refreshes: 9 in a whole run, one per aeon change. Never per frame.
- Render and GPU: shown vs off differ by less than the run-to-run noise.
- After the review fixes (final build, Remastered 1920x1080):
  - render 0.71 / 0.94 shown vs 0.76 / 1.00 off;
  - GPU 1.48 / 1.99 vs 1.32 / 1.95;
  - the card's own code 0.199 ms a frame.
  - The rise from 0.067 ms is the model turning every frame instead of 30 times a second (review finding 1); its
    off-screen render now runs at the frame rate.

## Owner check (try in the next build)

Start any battle where Yuna has aeons and open Summon.
- A card appears to the right of the command window. It shows the highlighted aeon's name, a portrait (its model
  turning, or the live portrait if it is already out), HP and MP (current / max), the Overdrive gauge, its 8 stats,
  and its Commands and Overdrive.
- Move the cursor with keys or pad, then hover rows with the mouse. The card follows both.
- It never covers the list, the party panel or the turn order.
- Press F7 for the Classic look: it becomes the game's navy window.
- In a small window it shrinks, and if it cannot fit anywhere it hides.
- Values should match Triangle › Aeons outside the battle.

## Lua-first notes

The card stays in C# next to the gear pane (`GearComparePane`), because it shares `GearPlacement.Fit`, the portrait
cache and `EnemyModelPreview`, which have no Lua surface yet.

The data, though, is a clean read-only blob ("FXAE"). It could be exposed to Lua as `battle.aeons()` later, so a mod
could restyle or replace the card. That is not done here.
