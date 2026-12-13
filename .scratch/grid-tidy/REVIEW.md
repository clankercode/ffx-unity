land with follow-ups
reviewed head 38df8ee8c

# B259 grid-tidy review (Opus, medium)

Lane head 38df8ee8c (ready f297f2ca8 + report). Review commit 3c287b2cd, then a docs-only merge of ffxu-dev
(10c3cb904).

## Findings

1. **USS values outside the grid: today's look is kept, so no lines were deleted.** For each rule I compared
   before/after pictures from players built at base 9554d6b2 (build 150) and at the lane head:
   - `ffxu-battle.uss:367` `.reserve-top`: the swap self-test reserve list (devsave 52, battle 34, 16:9) is the same.
     The reserve box differs in at most 2-4 px (≤57/255, animated portraits). The rest of the picture differs only in
     moving 3D models and effects. `pics/cmp/reserve-*.png`.
   - `ffxu-battle.uss:466` `.scan-stat`: the Scan popup (Larva) is the same. Diffs are the monster and effects only.
     `pics/cmp/scan-popup-before-after.png`.
   - `ffxu-party-picker.uss:194,250` `.picker-plinth-top`/`.picker-stat-row`: the plinth text rows differ ≤14/255.
     One 53×10 px spot reaches 67/255 (a model). `pics/compare-picker-plinth-2x.png`.
   - `ffxu.uss:166` `.char-rename-row-left`: no self-test reaches the rename rows. From the code, `flex-end` would
     bottom-align the labels where `stretch` top-aligned them; the labels are 19 px and 14 px. Not checked live
     (follow-up).
   - `pc-menu.uss:83` `.pc-report-input`: the bug-report box (devsave 7, field) is the same. Diffs are only the
     foliage above it (y < 413). `pics/cmp/bug-box-crop.png`.
   - The sphere-grid stats strip: the lane's own before/after pictures match (≤18/255, same text rows).
2. **The importer test** drives the internal `StyleSheetImporterImpl` (plus `Import(StyleSheet,string)` and
   `importErrors`) by reflection. It fails with a message naming any missing member. It runs in EditMode only (Editor
   asmdef) and takes about 0.2-0.3 s. Gap: if a Unity update left `importErrors` empty or changed what it holds, the
   test would pass with nothing checked. **Fixed** in 3c287b2cd: a shared `Import` helper plus a canary test that
   requires `align-items: baseline` to be reported.
3. **Dock `min-height: 160px`**: the floor only applies when the column is under about 230 px (a window under about
   360 px tall). Then the dock runs into the hint bar and `.sg-root` (overflow hidden) clips it, which matches the
   old `Max(160, …)` code. The screen edge is never crossed. The lane's 1280×600 before/after browse pictures are
   identical. At 4:3 and 16:9 the dock is about 390 px or more, so B256's layouts are unchanged.
4. **Explore self-test**: on map 71 with Rikku (id 41, nonzero position) it still walks to her and talks. On other
   saves `TargetAt` finds no NPC, so `explore` opens the grid from the field menu and logs that. The zoom and panel
   steps are the same. The phase-1 fail-fast "a battle interrupted the walk to the NPC" is correct, since a random
   battle there would otherwise time out much later. The class doc now says this (3c287b2cd).
5. **SyncDockLayout**: the behaviour is the same. The grid root sits at the panel origin, so `_dockArea.worldBound.y`
   equals the old `colTop + dockArea.layout.y`. The new NaN/≤1 and height ≤100 guards only skip layouts that aren't
   ready yet.

## Fixes

- 3c287b2cd `lane(grid-tidy): review: USS importer canary, explore doc`: `UssStyleSheetTests` gains the
  `ImporterStillReportsAnUnsupportedValue` canary, a shared importer helper and checked reflection. The
  `SphereGridSelfTest` doc covers the tutorial and field-menu paths and the battle fail-fast.
- 10c3cb904: merged ffxu-dev (BACKLOG and the B260 brief only).

## Checks

- `tools/unity.sh check`: compile ok, at the lane head and after the fix.
- EditMode `SphereGridViewTests|UssStyleSheetTests|BugReportTests|PartyPicker|CharacterRename|BattleMenu|Sensor`:
  71/71 at the lane head. `UssStyleSheetTests|SphereGridViewTests` after the fix: 12/12, canary passes.
- Live, x-boss hidden: `--devsave=109 --selftest-sphere-grid=explore` at 1024×768 PASS (map 203, field-menu path,
  zooms 0x7, panels logged). Swap (devsave 52), Scan and bug-report self-tests PASS on both base and head.
- Sweep `7 15 27` on x-left with the player synced at 38df8ee8c: 3/3 PASS, 3 exact map/update matches, worst mean
  9.228/255.
- Boxes cleaned after the runs (x-left, x-boss; grid-tidy-review and grid-tidy-review-base).

## Follow-ups

- Rename rows (`.char-rename-row-left`, `flex-end`): no self-test opens the rename screen. Look once in a build; if
  the subtitle no longer lines up with the name, delete the line.
- The canary depends on Unity reporting `baseline` as unsupported. If a future Unity version supports it, change the
  canary value.
