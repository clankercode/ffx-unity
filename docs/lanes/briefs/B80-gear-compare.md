# Lane B80 `gear-compare`: compare the selected weapon or armour with the worn one, in battle

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test boxes through `tools/xleft.sh`, commit messages without attribution lines). An Opus lane, high.

## Why (the owner, 2026-12-06)

"When changing weapons in battle, we should show a small comparison pane between currently equiped and what's
selected."

## What is there

- In battle, the command window's right page (`BattleMenuView.cs`, window kinds 7 and 0xf) lists Weapon and Armor:
  each cell is `0x5000 + slot`, and since lane B28 (e7745871) a gear cell carries its `g_Equipment` name record
  (`battle.rs` `gear_record`, `List` cells' `gear`; `BattleModel.cs` `ListCell.Gear`), so rows are named with
  `UiText.GearName`. The help line above the window shows the game's help for the row under the cursor.
- The equipment record (`upstream/ffx-rust/crates/ffx-kernel/src/schema.rs`, the `g_Equipment` slot: `name`,
  `in_use`, `flags`, `character`, `armor`, `equipped_by`, `formula`, `power`, `crit_bonus`, `slots`, `ability_1..4`)
  has what a comparison needs. Auto-ability names come from the `a_ability` table (schema `a_ability`, 108 bytes),
  which the game's text tables name.
- The actor wearing it: `ply_save` `+0x2d`/`+0x2e` are the worn weapon and armour slots (`equipped_by` is rebuilt
  from them).

## What to build

1. **Native: the two records.** While the Weapon or Armor list is open, the battle snapshot carries, for the row
   under the cursor and for the piece the acting character wears in that kind: name record, kind (weapon/armour),
   formula, power, crit bonus, slot count, the four auto-ability ids (and their name records), and the worn flag.
   Read them through ffx-rust's existing readers (`ms_get_save_weapon`, the kernel schema), not raw guesses; add an
   ABI version bump and a native test that builds the snapshot from a synthetic `g_Equipment`.
2. **The pane.** A small panel beside the command window (FFXU's battle UI style; both looks; inside `Ui.SafeArea` if
   B11 viewport has landed), shown only while the Weapon or Armor list is open and the cursor is on a piece:
   - two columns, "Equipped" and the selected piece, names on top;
   - auto-abilities as rows, with the ones the selected piece adds marked (+) and the ones it drops marked (−),
     same ones plain; empty slots shown as empty slots;
   - for weapons: power and crit bonus when they differ, and the formula when it isn't the usual one (e.g. "ignores
     defence", "damage by HP"), in plain words, not ids;
   - when the cursor is on the worn piece itself, say so ("Equipped") instead of comparing it with itself;
   - no layout jump while the cursor moves (fixed size), readable at 720p, no overlap with the help line, the CTB bar
     or the party panel at 16:9 and 4:3.
   Names and ability names from the game's own text (no hard-coded English).
3. **Self-test.** Extend the battle UI self-test (`BattleUiSelfTest.cs` weapon/armor modes from B28): open Weapon,
   move the cursor over two pieces, check the pane's two columns name the worn piece and the selected one and list
   their abilities; do the same for Armor. Pictures at 16:9 and 4:3 into `.scratch/gear-compare/`.

You may use Opus subagents (high or medium, never xhigh) for separable parts, e.g. one reads the game's equipment
and auto-ability text tables and the formula ids while you build the pane; keep at most two at once and close them
when done.

## Checks

- `tools/native.sh build linux && install-unity linux && test && clippy` (with `FFX_GAME_DIR` set),
  `tools/unity.sh check`, `tools/unity.sh test` (0 failed; EditMode tests for the comparison: abilities added,
  dropped and kept, empty slots, worn piece selected, weapon vs armour), `python3 -I tools/check-privacy.py`.
- The battle self-test on save 7 `--battle=8,0,4` (Tidus's and another character's weapons and armour) on x-left,
  both looks. The sweep `tools/xleft.sh sweep 7 15 27` exact. Cost with the list open: main-thread work mean/p95
  (should be near zero: decode on change only).

## Files you own

`native/ffx-unity-core/src/battle.rs` (the gear part of the snapshot) and its ABI header, `BattleModel.cs` (the new
fields), a new `UI/Battle/GearCompare*.cs`, `BattleMenuView.cs` (only to place and feed the pane),
`BattleUiSelfTest.cs` (the new modes), tests and `docs/` notes. If you need a hook elsewhere, say so in the report.

Other lanes now: B11 viewport in review (`Ui.cs`, `Ui.SafeArea`, the battle layout's safe area), B75 look-switch in
review (battle views' `-classic` sync), B76 fx-capture-cost, B77 pose-cost, B78 il2cpp, B79 intro-pyreflies, C1
shadow-harness in review. Merge `ffxu-dev` before you start and before you say ready.

## When done

Write `.scratch/gear-compare/REPORT.md` in the worktree: what the pane shows and how, the native fields and ABI
change, pictures, the checks with their numbers, what's left. Commit on `lane/gear-compare` (REPORT.md with
`git add -f`; `.scratch` is ignored).
