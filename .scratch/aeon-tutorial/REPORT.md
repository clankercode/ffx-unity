ready 35ce9d2c

# B196 aeon-tutorial: report

Branch `lane/aeon-tutorial`, code at 9045af45, merged again with ffxu-dev d34e1771 at 35ce9d2c (docs only). Lane commits: aebdef67 (native
reader), d2229f77 (pages, skip, setting, tests), ddfd1d47 + 3a3473e7 + bebb499c (live check), 709ae804 (docs).

## Census: story tutorials on the tutorial controller (menu slot 0x16, `TkMenuCtrlTuto`)

The controller's entry table has 7 entries. The event scripts call it 5 ways (read-only script survey, 398
event scripts):

| Entry | Room (event) | Section it runs beside 0x16 | What the game shows | FFXU before | FFXU now |
|---|---|---|---|---|---|
| 1 | `cdsp00` (Al Bhed ship, Rikku) | 0x13 Sphere Grid | the grid with demonstrations | B32 grid page (fine) | same + Skip tutorial |
| 3 | `guad00` (Guadosalam) | 9 Customize | gear list, then abilities with item costs | **blank** | Customize page |
| 4 | `genk00` (Moonflow north bank, Belgemine, after her duel) | 7 Aeons | an aeon's commands, growth list with item costs, stats | **blank** (owner report) | Aeons page |
| 4, 5 | `lmyt01` | 7 Aeons / 0x15 Overdrive | the same Aeons steps, Overdrive modes | blank | Aeons page / Tutorial frame |
| 5 | `nagi00`, `dbg_nagi00` | 0x15 Overdrive | Overdrive mode list | blank | Tutorial frame (help line + skip hint) |

Entries 0, 2 and 6 are unused. So 3 of the 4 sections the controller runs (Aeons, Customize, Overdrive) had no
FFXU page.

## Cause and fix

**Cause:** FFXU draws the Triangle menu itself (B150-B153 field menu pages). `FieldMenuView` had pages for the
party, status, sphere grid and so on, but none for slot 7 (Aeons), slot 9 (Customize) or slot 0x16 (the tutorial
frame). When the controller opened those sections, nothing of FFXU drew, and the game's own (Iggy) screens are not
drawn in FFXU. The screen was black except for the tutorial's message window (the owner's snapshot: MainMask
0x400080). The skip had no route through these sections either: `CutsceneSkip` only allowed the grid under the
controller.

**Fix (the class: every slot the controller runs now has a page, and the frame catches any step no page draws):**
- Native reader of the two sections' state (aeon, commands, cursor, growth list with item and count, Customize gear and
  ability lists, help line, labels): `native/ffx-unity-core/src/extra_menus.rs:376` (`read`), slot pick at `:210`,
  ABI `native/ffx-unity-core/src/abi/extra_menus.rs:13` (`ffxu_extra_menus_state`), header
  `native/include/ffx_unity_extra_menus.h`. C# record `Runtime/UI/FieldMenu/ExtraMenusState.cs`.
- Pages: `Runtime/UI/FieldMenu/ExtraMenuPages.cs:93` (`AeonsPage`), `:162` (`CustomizePage`), `:213`
  (`TutorialPage`: the controller's frame with the step's help line and how to skip, drawn only when no other page
  shows the step). Registered in `Runtime/UI/FieldMenuView.cs:91`, with order at `:147`.
- Skip: `Runtime/UI/CutsceneSkip.cs:66` (`TutorialSectionMask`: Aeons, Customize and Overdrive are tutorial
  screens under 0x16, so a skip runs through them) and `:363` (`TutorialKey`: Cancel backs out of a section with
  nothing waiting, as a player does. The controller then ends and restores the save itself, so skip state ==
  played-through state). `Runtime/UI/PauseView.cs:490` (`SkipTutorial`).
- "Skip tutorial" control: `Runtime/UI/SkipTutorialButton.cs` sits lower left, styled like Skip FMV, with End (the Skip a
  movie key), pad L3 and a mouse click. The pure controller logic is at `:33`.
- Setting: Settings › Game › "Story tutorials: Skip | Show" (`Runtime/UI/OptionsPanel.cs:350`,
  `Runtime/UserSettings.cs:209`, default Skip, each tutorial skipped once as it opens). Command line
  `--tutorial-skip=on|off` (`UserSettings.cs:381`). Automated runs default to Show.
- Developer saves: **devsave 47** (djyt01, story 1020) reaches Belgemine. The check jumps to genk00 (room 0x4b),
  talks to her, takes and wins the duel (`--battle-win`), confirms the results screen, and the aeon tutorial opens.
  Devsave 48 (genk06) is past her: the save byte at storage offset 0x7 bit 2 is set, so she is not spawned.
  **Devsave 49** (genk13, story 1070) reaches the Customize tutorial: entering guad00 (room 0x87) plays it.
- Live check: `Runtime/SelfTests/TutorialSelfTest.cs` (`--selftest-tutorial=play|skip|auto`), documented in
  `docs/dev-tools.md`.

## Pictures (all in `.scratch/`)

- Before, two owner reports of the same class (read-only):
  - Aeons: `/data/projects/ffx-unity/.scratch/owner-2026-12-10/reports/2026-12-10_0311_genk00/screenshot.png`,
    MainMask 0x400080 (slot 0x16 + 7), black but for one message window.
  - Customize: `/data/projects/ffx-unity/.scratch/owner-2026-12-10/reports/2026-12-10_0350_guad00/screenshot.png`
    (build 109, guad00, ×2: "customize tutorial is blank (and should be skippable when we implement it)"),
    MainMask 4194816 = 0x400200 (slot 0x16 + 9). The live guad00 runs below pass with this exact mask
    (`mainMask=0x400200 page=Customize slot=9 tutorial=True`), drawn and skippable.
- After, Belgemine's aeon tutorial (60 per run):
  `.scratch/aeon-tutorial/shots/{play,skip,auto}-remastered/`, `{play,skip}-classic/`. For example
  `play-remastered/play-remastered-05-step-04.png` (Aeons commands + Skip tutorial button) and
  `play-remastered/play-remastered-40-step-39.png` (growth list with item costs).
- After, Guadosalam's Customize tutorial: `.scratch/aeon-tutorial/shots/guad-{play,skip,auto}-remastered/`,
  `guad-{play,skip}-classic/`. For example `guad-play-remastered/play-remastered-60-step-59.png` (abilities with
  their item costs).

## Checks

- `tools/unity.sh check`: compile ok (after the ffxu-dev merge too).
- `tools/unity.sh test EditMode "Tutorial|CutsceneSkip|SphereGrid|FieldMenu|Message"`: **181/181 passed** after the
  merge (175/175 before). TutorialPagesTests adds 15 tests.
- Native (touched): `tools/native.sh clippy` clean, tests **480 passed / 0 failed / 3 ignored**, build +
  install-unity ok (after the merge).
- Live on x-boss, 1280×720 Vulkan, headless. Each run PASS, **0 blank frames**:

  | Tutorial | Mode | Look | Steps | Closed after | STATE hash |
  |---|---|---|---|---|---|
  | Aeons (genk00) | play | Remastered | 85 | 35.2 s | 4da6a3183c57 |
  | Aeons | skip | Remastered | 85 | 15.1 s | 4da6a3183c57 |
  | Aeons | auto (setting on) | Remastered | 84 | 13.7 s | 4da6a3183c57 |
  | Aeons | play | Classic | 85 | — | 4da6a3183c57 |
  | Aeons | skip | Classic | 86 | — | 4da6a3183c57 |
  | Customize (guad00) | play | Remastered | 94 | 31.0 s | e36de2ecc90f |
  | Customize | skip | Remastered | 96 | 16.0 s | e36de2ecc90f |
  | Customize | auto (setting on) | Remastered | 96 | 15.9 s | e36de2ecc90f |
  | Customize | play | Classic | 94 | 31.0 s | e36de2ecc90f |
  | Customize | skip | Classic | 96 | 16.4 s | e36de2ecc90f |

  STATE covers story, map, gil, items, key items, party, AP and commands. Skip and auto match playing it through in
  both tutorials. Logs are in `.scratch/xleft/` (20261210-0622..0645).
- `tools/xleft.sh sweep 7 15 27` (x-left): **3/3 PASS, 3 exact map/update matches**, worst mean RGB difference 9.208
  (save 7), median 6.896.
- The Sphere Grid tutorial (entry 1) was not rerun live. Its page is B32's. This lane only adds the skip button
  there, and the EditMode tests cover its visibility and skip rules.

## Cost (x-boss, 1280×720, `--tutorial-cost=4`, ms mean / p95)

| Look | Window | Main-thread work | Render thread | GPU |
|---|---|---|---|---|
| Remastered | field | 1.716 / 3.050 | 0.584 / 0.802 | 1.177 / 1.853 |
| Remastered | tutorial (Aeons page) | 2.312 / 4.212 | 0.694 / 0.956 | 1.365 / 2.011 |
| Classic | field | 0.808 / 1.301 | 0.172 / 0.237 | 0.398 / 0.410 |
| Classic | tutorial (Aeons page) | 0.885 / 1.877 | 0.208 / 0.292 | 0.404 / 0.460 |

The page itself (native read + rows) costs 0.033-0.048 ms per render. The rest of the tutorial-vs-field difference is
the menu backdrop and UI Toolkit drawing, the same as for the other Triangle menu pages. Outside a tutorial the button
costs nothing: one bool test per frame and no panel until first shown.

## Owner check (try in the next build)

"Story tutorials: Belgemine's aeon tutorial (Moonflow north bank, after her duel) and Guadosalam's Customize
tutorial now show FFXU's Aeons/Customize pages instead of a black screen, in both looks. A 'Skip tutorial (End /
L3)' button sits lower left while one runs, and clicking it, End or pad L3 ends it with the same result as playing
it through. Settings › Game › Story tutorials is Skip by default (each tutorial skips itself as it opens). Set Show
to play them."

## Lua vs C#

C#. The pages are subclasses of `FieldMenuPage`, the C# page set `FieldMenuView` draws for the whole Triangle
menu. The skip is part of `CutsceneSkip`/`PauseView` (C#), and the record comes from a native reader every
frame. The Lua mod API has no hook for field-menu pages yet. Exposing `ExtraMenusState` to Lua would let mods restyle
these pages: a candidate for the next lua-api lane, not done here.

## Follow-ups

- Overdrive (slot 0x15, entry 5 in nagi00, and lmyt01) gets the Tutorial frame (help line + skip). Its mode list is
  not drawn as a page yet: a small Overdrive page on the same native record would complete it.
- The JP name garble in devsave pictures is the known devsave-copy behaviour (B171), not this lane's.
