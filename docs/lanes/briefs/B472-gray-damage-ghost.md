# B472 gray-damage-ghost: a grey "-9,999" under enemy HP bars

Owner report, build 209, Remastered. Read only its text, screenshot and `snapshot.txt`; never load or copy a
report's saves.

1. `.scratch/owner-2026-12-16h/reports/2026-12-16_1426_bvyt00_a/` (Bevelle Tower of Light, battle, 3 Warrior Monks at 1400/1400 HP, Rikku's command
   window open): "Warrior monk in the middle there and on the RHS has like -9999 or something in gray under their health
   bars. it's weird, not sure where that comes from." The screenshot shows a pale grey-lilac "-9,999" partly behind the
   middle and right bars; the monks are at full HP.

## What is known

- The grey text sits just under the over-head HP bars (boss-bars/battle-info mod HUD, `Runtime/Modding/ModHudAnim.cs`,
  `ModHudModel.cs`; B320 boss-bars, B338 overkill, B330 damage-number linger, B375 overhead badges; battle damage
  floats `BattleHudView.cs`, `BattleDamageSelfTest`). -9,999 is the cap; a stale or preview number (e.g. a ghost of a
  previous battle's overkill/damage float, or a damage preview for the highlighted action) is the likely source.
- Build 209; check later builds' changes (B330, B338, B412, B452) before calling it new.

## Do

1. Find what draws it: search every float/preview path for a grey style and for values carried across battles or
   targets (pooled labels not cleared, a preview of the selected Skill, a linger that never ends).
2. Fix the class: every pooled battle float is cleared on battle start/end and on target change; nothing shows a value
   with no damage event behind it. A test that fails first (a pooled float from battle A must not show in battle B).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "BattleHud|BattleDamage|BossBars|Overkill|ModHud|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live, developer saves only, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/gray-damage-ghost`: two battles in a row with a
  big hit in the first; a picture at the start of the second.
