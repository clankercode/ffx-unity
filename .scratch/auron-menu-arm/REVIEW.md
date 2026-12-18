land with follow-ups
reviewed head 3615a3eee

# B542 auron-menu-arm review

Reviewer: Opus (high). Lane head was dc7e450d1. I merged ffxu-dev (42943e1e2) on top as 3615a3eee, with no conflicts.

## Findings

1. **The rule holds for every party member, and the game itself shows it is a pose-set rule.** The x-boss pose logs in
   `.scratch/xleft/` (the lane's runs) are the evidence:
   - Auron (c003) on 0x31001 (battle idle, kami00_a): `hidden models 2`.
   - Auron on 0x31064 (field idle): `hidden models 1`, both in nagi00 and in kami00_a. Runs 937151 and 937152 caught
     him in battle on his field motion, and the game still hid model 1.

   So the game swaps the pair by the motion set, not by field versus battle. `HiddenParts.ForPose` keys on the clip's
   set (`ReserveIdle.Clip.Kind`), which is the same thing.

   No other party model hides a part by pose:
   - c001, c002, c004, c005, c006 and c008 show `hidden models none` on every logged motion.
   - Rikku's (c007) model 1 on 0x71001 is her claw forearm, the game's `MsHideArm`. It is not a pose pair, and
     `clawOn` already covers it.

   `PoseParts` is non-zero only for c003. For every other model `ForPose` returns the game's mask unchanged, and
   outfit models (c10x/x2) remap all-or-nothing as before. A figure can show no arm or both arms only if `game` already
   had that, which would be the field's state and not a menu cut. Aeons and guests never reach `PartsMask`, because
   LoadingView applies it only when `_aeonIsParty` is set.

   Every menu figure is covered:
   - the chooser (`ApplyParts`, plus its census);
   - the StateView3D reserve portraits;
   - the loading-screen party.

   The status, equip and "use on whom" pages draw the same PartyPickerStage figures, and the lane's
   `after/0[1-8]-*` stills cover both looks.
2. **StateView3D.** The only hunk is at line 2195, inside the `reservePortrait` branch, which is drawn on the hidden
   layer. The field and battle actor path at line 2306 (`_hidden.Mask` → `RemapHiddenPartsMask` → `Apply`) is
   unchanged, as `git diff ffxu-dev...HEAD -- StateView3D.cs` shows: one hunk.
   - The new work is one `Dictionary.TryGetValue` per reserve portrait per frame, only in the reserve branch. It
     allocates nothing.
   - `PoseOf` is a null check.
   - `ForPose` is pure bit arithmetic.
   - `ThePartsRuleAllocatesNothing` now includes the battle and field pose cases, and it passes.

   The lane's field sheet (`sheet-field-party.png`) shows Auron's arm tucked in his coat in both looks, as the lead
   saw.
3. **The tests check the real tables and fail on the old code.** Mutation check: I made `ForPose` return the game's
   mask, which is the pre-B542 rule, and ran `MenuFigure`:
   - 3 of 13 failed: `AnAuronFigureOnHisBattleIdleShowsTheArmInTheSleeve`,
     `EveryPartyFigureShowsTheGamesSubmeshesForThePoseItPlays` and `ThePartsRuleAllocatesNothing`.
   - I restored the file afterwards (`git diff` empty).

   The tests call `MenuFigure.PartsMask`/`PartsAgree`, which run on the real `HiddenParts.MenuDefault`, `PoseParts`
   and `BattleDefault` tables. The chooser test stages a real `PartyPickerStage` member and reads the submesh cut back
   from the renderers.
4. **Minor gap (not fixed, follow-up).** On the first frame a reserve portrait is shown, StateView3D applies the parts
   before `ReserveIdle.TryFor` has stored the clip, so `rClip` is null and the mask is the game's own. From the next
   frame it uses the battle pair. For Auron in a battle the game's mask is already the battle pair, so nothing changes
   in practice. The mask would differ only if he were in battle on his field motion, as in runs 937151/2. Even then,
   the portrait waits for its first pose before drawing (`BattlePortraits skips drawing until the first pose is
   applied`), so the frame is not seen. This is not worth a change in StateView3D now.

## Fixes

None. I found nothing that needed a code change.

## Checks

- Merge of ffxu-dev: 3615a3eee, clean.
- `tools/unity.sh check`: `FFXU compile ok` (exit 0).
- `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"`: ok. It selects all 1 changed test class
  (MenuFigureTests, 10 tests).
- `tools/unity.sh test EditMode <filter>`: 207 total, 207 passed, 0 failed, 0 inconclusive, 0 skipped. The filter is
  in `.scratch/auron-menu-arm/filter.txt`:
  `MenuFigure|PartyPicker|HiddenParts|Portrait|ReserveIdle|LoadingView|StateView3D|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|StaticTablesGuard`
- Mutation run (old rule): `MenuFigure` 13 total, 10 passed, 3 failed, as expected. Log:
  `.scratch/auron-menu-arm/review-mutant.log`.
- Live: no rerun, since there was no code fix. The lane's x-boss run 20261218-123922 (`--selftest-party-picker
  --devsave=82 --picker-models`, on dc7e450d1) logged census 7/7 agree on every page, PASS. Since then the branch only
  gained ffxu-dev's unrelated airship-map files.
- `git diff --name-only ffxu-dev...HEAD`: lists no picture, frame, clip or dump.

## Implementer quality (Opus)

Good:
- It found the real cause: the game swaps a pose pair, and the menus took the field's pair onto a battle idle.
- It backed the cause with `--selftest-pose` hidden-model logs from battle and field instead of guessing from
  pictures.
- It wrote a small pure rule (`ForPose`) and wired it into all three menu-figure paths, so there is one rule for the
  whole class.
- The census was extended to accept the pose pair.
- Tests run on the real tables, and the allocation test was extended.
- The docs (`docs/cloth.md`) were updated, and the report is accurate.

Weak:
- Its own report notes the pose run's battle shots don't include a battle where Auron is on his battle idle beside
  the reserve portraits.
- It missed the first-frame reserve-portrait order (finding 4).
- The test name `EveryPartyFigureShowsTheGamesSubmeshesForThePoseItPlays` hard-codes the expected masks, though the
  hard-coded values are the logged truth.

## Follow-ups

1. StateView3D reserve portraits: resolve the clip (`TryFor`) before the parts cut, so the first frame uses the right
   pose pair. This is cosmetic only and probably unseen (finding 4).
2. A live battle run with Auron in reserve on his battle idle, to log the reserve portrait's applied mask (`2`).
3. If an FFX-2 outfit or other model ever gets pose-bound alternates, add rows to `PoseParts`/`BattleDefault`, and
   map them by id for remapped models (outfits are all-or-nothing today).

## Owner check

In the party chooser (Sphere Grid › Choose a member, and the other triangle-menu pages), and in the battle reserve
portraits, Auron's free arm hangs out of his coat sleeve with a relaxed hand, in both Remastered and Classic. There is
no empty sleeve and no stiff hand across his chest. When he walks in the field, his arm is still tucked inside the
coat, as in the game.

## New stills

None. This review took no new stills, because there was no code fix. The lane's sheets are
`.scratch/auron-menu-arm/sheet-chooser-auron.png`, `sheet-chooser-party.png` and `sheet-field-party.png`.
