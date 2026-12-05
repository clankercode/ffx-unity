# Lane B48 `sensor`: Sensor (and Scan) in FFXU's battle HUD

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, player runs
only through `tools/xleft.sh`, commit messages without attribution lines). "Configurable" is defined in `GLOSSARY.md`.
An agy lane.

## Why

The owner, 2026-12-05 20:53: "implement sensor for battle." And: "valefor has sensor so can test that at the same
time" (the Valefor and Garuda battle, the owner's save 51).

## The owner's save (read-only)

- The save: the main tree's `.scratch/owner-2026-12-05/valefor-garuda-51/ffx_051-valefor-garuda` (an FFXU save, 26880
  bytes), with the owner's `Player-owner.log` beside it. The battle is `bsil05_50` (Valefor against Garuda, `m230`).
- Copy it into your lane's run folder and load it with `--loadpack=<copy>`. Never write to the original. Delete every
  copy (x-left and x-boss) when you're done. Lane always-1x uses the same save for a waterfall bug, with its own copy.

## What FFXU does now (read it first)

- **The battle HUD is FFXU's own:** `Runtime/UI/BattleHudView.cs` (party rows: names, HP, MP, Overdrive),
  `Runtime/UI/BattleMenuView.cs` (the command window, its help box and the target's name), `Runtime/UI/Battle/`
  (turn-order bar, status line, target outline, data in `BattleData.cs` / `BattleModel.cs`). Fiends show no HP: lane
  B10's rule is that hidden values stay hidden "unless the game shows them (Scan or Sensor)".
- **Sensor** is a weapon auto-ability (ffx-rust `crates/ffx-battle/src/gear.rs`, `SENSOR = 0x8000`); Valefor has it
  innately. In the game, a character with Sensor who aims at a fiend sees its HP (and its help text) in the target
  window. **Scan** shows the full help once cast on a fiend.
- **The game's own help line:** `BattleStatusLine.cs` reads `g_BtlSimpleHelpMes`; find where the game decides that a
  target's HP and help are shown (the battle's target window, its Sensor check, its Scan flag per fiend), in ffx-rust
  (`upstream/ffx-rust/`, read-only; `docs/formats/battle.md`, `symbols/ffx.sym`).

## What to do

One commit each; stop after any step if the next turns out large, and say so in the report.

1. **Find the game's rule.** Where the game decides, while aiming, that a fiend's HP is shown (the acting character's
   Sensor, Valefor's innate one, any other source) and what it shows: current HP only, or HP/max, MP, the help text.
   Same for Scan (per-fiend flag, what the help window shows). Read it live, from the snapshot or a native read; add
   what's missing to the snapshot with a native test.
2. **Show it in FFXU's HUD.** While aiming with a Sensor character: the targeted fiend's HP (as the game shows it) next
   to its name in the target line, and its help text in the help box. With Scan: the game's Scan window content, in
   FFXU's style. Nothing shows for a character without Sensor, and nothing for fiends the game hides it for. Both
   looks; keyboard, pad and mouse aim (lane B28's body picks).
3. **Check it live.** The owner's save 51 (Valefor has Sensor): aim at Garuda, pictures of the target line and help.
   A party member without Sensor in a developer-save battle (`--battle=6,0,0 --devsave=7`): nothing shown. If a
   developer save or `--battle` has a Sensor weapon (Wakka's or a found one) or Scan, use it and say which.
4. **A self-check** (`--selftest-sensor`): starts the battle, aims at a fiend with and without Sensor, and fails if the
   HP shows when it shouldn't or doesn't when it should; stops in about 5 s when stuck.

## Checks

- The 3-save sweep (7, 15, 27) stays exact at ×1.
- `--selftest-overdrive --battle=6,0,0 --devsave=7` and `--selftest-portraits` still pass.
- Gates: `tools/unity.sh check`; `tools/unity.sh test` (EditMode, 0 failed, tests for the rule); native tests and
  clippy if native changed, and the plug-in's export count in the report.

## Files you own

- The target line and help box in `BattleMenuView.cs` (keep the change small), a new `Runtime/UI/Battle/Sensor*.cs`,
  the snapshot or native read for the Sensor/Scan state, the self-check and tests.
- Other lanes now: ctb-portraits (in review: `BattlePortraits.cs`, `PortraitFraming.cs`), tutorial-text
  (`MessageView.cs`, `message_text.rs`), always-1x (`Runtime/Effects/`), third-person-view (`Runtime/Cameras/`,
  `GameInput.cs`), resume-control (`MovieView.cs`), sword-tassels (`StateView3D.cs`, `ClothView.cs`), upscalers
  (`Runtime/Look/Upscale/`), the shadows review, foliage, the Kiro sphere-grid job. Don't edit their files.

Merge `ffxu-dev` before you start and again before you say ready. Unity re-saves settings assets during checks:
restore them before committing (RULES).

## When done

Write `.scratch/sensor/REPORT.md` in the worktree: the game's rule (with where it's read), what FFXU shows and when,
the pictures (paths), the self-check, the checks with their numbers, and anything left. Commit on `lane/sensor`.
