# B80 gear-compare: report

Lane `lane/gear-compare`; ffxu-dev last merged at 5664d908 (code last changed at ab460829). The owner asked (2026-12-06): "When changing weapons in
battle, we should show a small comparison pane between currently equiped and what's selected."

## What the pane shows, and how

While the battle's Weapon or Armor list is open (the Equip page), a fixed-size pane (360 panel units wide, one height
whatever the cursor is on) appears beside the command window:

- two columns, **Equipped** (the piece the choosing character wears of that kind) and **Selected** (the piece under the
  game's cursor), each named from the game's own gear names (`UiText.GearName`);
- their auto-abilities row by row from the game's `a_ability` names: `+` the selected piece adds it (green), `−` it
  drops it (red), plain both have it; empty slots read "· empty slot"; slots past the piece's count are blank;
- for weapons the power and crit bonus when they differ (`Power 16 → 20`, green only when nothing gets worse; armour
  shows its crit bonus only), and a damage formula other than the usual one in plain words ("Ignores defence",
  "Always 9999 damage", …; a formula the selected piece would lose is said: "Loses: …"; both when both apply);
- on the worn piece itself the Selected column says "Equipped" instead of comparing it with itself.

The texts are set only when the comparison changes (`GearCompareModel.From` returns false otherwise: 8 refreshes in a
whole run). Classic look uses the navy of the other specialised windows (Overdrive screens, tabs); Remastered uses the
battle's teal glass.

**Placement** (`GearPlacement.Fit`, a pure function with tests): the first spot clear of the command window, the help
box, the party panel and the CTB bar (12-unit gap), inside the safe area less its margin:
beside the window, bottoms level → raised just above the party panel → above the help box; then each again at 90/80/70%;
with none clear the pane hides rather than cover anything. Live: "beside" at 80% and 100% Interface scale, "raised" at
130% in both looks at 16:9 and 4:3. It allocates nothing per frame.

## Native fields and ABI change

Battle view FXBV **version 3 → 4** (`native/include/ffx_unity_battle.h`, `native/ffx-unity-core/src/battle.rs`):

- header grows to 72 bytes; bytes 68..71 = `[has_compare, 44, 20, 0]` (block size, piece size, spare);
- a 44-byte block after the cells: `[kind (0 weapon / 1 armour), flags (1 selected, 2 worn, 4 cursor on worn), 0, 0]`
  then two 20-byte pieces (selected, worn): `u16 id, u8 kind, u8 formula, u32 name, u8 power, u8 crit, u8 slots, u8 0,
  u16[4] abilities`;
- both pieces are `g_Equipment` records read through ffx-rust's `MsGetSaveWeapon`; the worn one from the character's
  `ply_save` `+0x2d` (weapon) / `+0x2e` (armour); the selected one from the list's cursor cell;
- `ffxu_kernel_name` kind 8 names `0x8000 +` an `a_ability` id.

C# reads it in `BattleView` (`GearCompare`/`GearPiece`); older views (v3) leave the pane hidden.

## Checks (merged tree; commit given per line)

| Check | Result |
|---|---|
| native build + install-unity + test + clippy (2358bbfa) | 292 passed, 0 failed, 3 ignored; clippy clean; plug-in installed "built at 2358bbfa" |
| `tools/unity.sh check` | FFXU compile ok (5664d908) |
| `tools/unity.sh test` (EditMode) | full suite at 2358bbfa: 1434 total, 1427 passed, **0 failed**, 7 skipped; `test EditMode "GearCompareTests|BattleUiTests"` at 5664d908 (after hp-orange also touched BattleUiTests): 84/84 passed |
| privacy check | clean on every commit |
| live self-test, x-left, player ab460829 | **12/12 PASS** (below) |
| sweep `tools/xleft.sh sweep 7 15 27` (ab460829) | 3/3 self-checks PASS, 3 exact map/update matches, 3/3 within 12/255 (median/worst 6.901/9.169) |
| cost, exclusive, 1861×1024 Vulkan, Remastered | see below |

Live runs (`--devsave=12 --battle=34,0,0 --selftest-overdrive=weapon|armor`, `runs3/SUMMARY.txt`): weapon in both
looks at 16:9 and 4:3; armour in both looks at 16:9 (`--gear-allow-plain`); weapon at 130% Interface scale in both looks
at 16:9 and 4:3 ("raised"); weapon Classic at 80%; Yuna's armour (`--gear-actor=1`, 4:3). Each visits the worn piece and
every other piece and checks: names against the game's text, every row's +/−/kept/empty mark against marks worked out
from the two raw records, the stats line against raw power/crit, the pane's fixed size, and that it overlaps neither the
help line, the window, the CTB bar nor the party panel. Weapons: 3 other pieces, 2 selected-side ability rows checked
(two pieces that add an ability the worn one lacks); Yuna's armour 1 row.

**Cost** with the Weapon list open, 4 s pane shown vs 4 s pane switched off (`--gear-cost`, exclusive GPU):

- 41e1c84b (before the last two ffxu-dev merges): main-thread work less waits **0.62 / p95 3.92 ms shown vs 0.51 / 3.82
  off**; render 1.32 / 1.67 vs 1.36 / 1.72; GPU 2.46 / 2.83 vs 2.44 / 2.82; the pane's own code **0.0021 ms a frame**.
- ab460829 (merged): render 1.38 / 1.69 vs 1.31 / 1.67; GPU 2.52 / 2.85 vs 2.52 / 2.85; the pane's own code
  **0.0044 ms a frame**. Main-thread work reads 0.00 both ways here: the shared `WorkRecorders` subtraction (frame time
  less present wait and WaitForTargetFPS) clamps to 0 on this build, so that line says nothing; the pane's own timed code
  is the reliable figure. (Follow-up below.)

The 0.1 ms main-thread mean difference at 41e1c84b is within run noise next to the pane's own 0.002 ms; render and GPU
are flat within ±0.07 ms.

## Pictures (`.scratch/gear-compare/`, not committed)

- `runs3/weapon-remastered-169-gear-weapon-cell1-remastered-1861x1024.png`: default, beside the window
- `runs3/weapon-classic-169-ui130-gear-weapon-cell1-classic-1861x1024-ui130.png`: 130% Classic, raised (was the failure)
- `runs3/weapon-{remastered,classic}-43-gear-weapon-{worn,cell1}-*-1440x1080.png`: 4:3
- `runs3/armor-*-gear-armor-worn-*.png`, `runs3/armor-yuna-remastered-43-*.png`: armour, Yuna
- 42 pictures in `runs3/`; earlier rounds in `runs/` and `runs2/` (incl. the `gear-weapon-FAIL-classic-1861x1024-ui130`
  picture of the overlap the review found).

## Deviations from the brief

- **Save 12 with `--battle=34,0,0`, not save 7 / `8,0,4`:** save 7 gives Tidus one weapon (nothing to compare), and
  8,0,4 is Yuna's summon tutorial where no command turn comes. Save 12 gives Tidus four weapons and two shields.
- **`--selftest-overdrive=weapon|armor`, not BattleUiSelfTest:** the Equip-page list check already lives there.
- **Yuna, not Kimahri,** for "another character": Kimahri isn't in save 12's party.
- **Armour runs need `--gear-allow-plain`:** Tidus's other shield has no auto-abilities, so no selected-side row exists to
  check on save 12 (Yuna's armour run checks one without the flag).
- **0 stats lines checked live:** no two pieces in these lists differ in power or crit; the line is covered by EditMode
  tests (`WeaponStatsShowOnlyWhenTheyDiffer…`, `TheStatsLineIsBetterOnlyWhenNothingGetsWorse`).

## Review

Opus-high review (`REVIEW.md`): "land after fixing 1 and 2".
1. Pane covered the party panel above ~105% Interface scale: fixed in 41e1c84b, which still failed at 130% 16:9 Classic,
   then replaced by `GearPlacement.Fit` (8360a8e1, allocation-free ab460829). Live 130% PASS in all four layouts.
2. Self-test never checked the selected column; 4:3 runs were 16:9; no cost run: fixed (every piece visited, raw-record
   marks, real `--width/--height` windows, `--gear-cost`).
3-7 (nits): both lost/gained formulas said; stats green only when nothing worse; test comment; no first frame at the
   corner (laid out hidden until placed); header byte 71 documented. All fixed in 41e1c84b.

A USS `~` sibling selector had dropped the whole sheet in the player (found live): fixed in 9dc284de with a test that
the sheet imports without errors or warnings.

## What's left

- `ClickToMoveSelfTest.WorkRecorders` main-thread work reads 0.00 ms on the merged build (both with and without the pane):
  worth a look by whoever owns the frame-work recorders (frame-audit); the pane's own timed code stays at ~0.004 ms.
- Stats line not seen live (no differing pieces on developer saves); a save with differing power would show it.
- Owner check: open Equip › Weapon in a battle and move the cursor (both looks, a large Interface scale).
