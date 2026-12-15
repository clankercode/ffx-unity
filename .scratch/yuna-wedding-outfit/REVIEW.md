land with follow-ups
reviewed head c79a4766d

# B439 yuna-wedding-outfit: Opus-high review

Reviewed `lane/yuna-wedding-outfit` at the lane's `ready 4377c9f22` plus the ffxu-dev merge c79a4766d (merged first, as
asked). No code fixes were needed: every check below passed, and the open points are follow-ups, not blockers.

## Findings

1. **Model ids: correct.** From the game's model data (read-only, texture dumps), c121 (HD) and c043 (standard) are
   Yuna's wedding dress; c122 and c044 are Seymour's. c921 is a variant of the dress that uses c121's texture. The lane
   leaves it unmapped, which is fine.
2. **Classic mapping: right.** Classic c002 → c043 and c102 → c121. This matches how the FFX-2 swap already treats
   c102 (always HD) and keeps Classic on the low-poly model wherever the game draws c002. Live, Classic shows c043
   (`visual=c043`) in the field and in battle; Remastered shows c121.
3. **No wrong swaps.** `PickOutfit` only swaps the party models c002 and c102. These keep their own models:
   - Yuna's story outfits;
   - the game's own c121/c043 in the real wedding scenes;
   - aeons and summons (the lane's summon clip shows the aeon, not the dress);
   - any second Yuna actor that uses a different model id.

   A cutscene with c102 gets c121, which is intended (the HD dress for the HD cutscene model).
4. **Settings row: sound.**
   - Old files load unchanged: `""` and `"x2-gunner"` keep their meaning, and on/off switches still map.
   - Unknown ids normalise to null, which falls back to FFX.
   - `wedding` needs no FFX-2 data, and that holds on every path: settings load, `--yuna-outfit` / `--x2-yuna`, and
     `--no-x2-data`.
   - No mod or Lua path exposes outfits.
5. **Per-button greying: sound.**
   - `ChoiceAvailable` is consulted by `StepAvailable` (keyboard and pad arrows, wheel), `Pick` and `Click` (mouse).
     It is also consulted by the OptionsPanel write guard, so all four input paths skip or refuse the greyed FFX-2
     button.
   - `RefreshAvailability` returns early without allocating when no row uses the feature.
   - The Rikku row is unchanged and still greys out whole (`enabledWhen: X2ArchiveAvailable`; see the lane's
     `settings-no-x2.png`).
   - No other row sets `ChoiceAvailable`.
6. **Live look (merged head, x-boss, devsave 105):**
   - **Battle, Remastered:** Yuna leads the party (`--party=01000405ff020306`) and a 360-frame clip records her
     Attack: run in, swing, run back.
   - **Battle, Classic:** the same run.
   - **Field, both looks:** field walk runs.
   - No T-pose, no foot sliding I could see, scale right next to Tidus and Wakka.
   - The staff grip is good in the victory and idle poses, and the right hand is clean in the field close-up.
   - The dress is open at the front by design, as the game's c121 is.
   - The gravity drape keeps the long back panel hanging and swinging during the run, with no visible clipping through
     the legs at 1280×720.
   - The only differences between Classic and Remastered are the expected ones (model detail and Classic's flatter
     shading).
7. **sizeRatio of 0.47 in the Remastered battle clip log.** It was measured mid-attack, when the lane's canonical
   retarget meets an attack motion. The victory and field runs give 0.83, which matches the lane's report. The ratio
   compares the mean bone spread of the game rig with the shown rig, so a different skeleton with extra bones reads
   low. The pictures show no shrinking, so this is not a bug. It is a note on the metric only (follow-up 4).
8. **Blink on the unswapped c121.** In the game's own wedding scenes the model is not swapped, so `CreateBlink` skips
   it and the game's facial animation drives it, as with c102 elsewhere. This is not a regression.

## Tests fail first

The lane kept no failing run, so I made one. In the worktree I checked out ffxu-dev's version of every runtime file the
lane changed and kept the lane's tests (file list in `review/tff-files.txt`), then ran `tools/unity.sh check`.

The check fails with 25 `error CS0117/CS1061` compile errors against the lane's new tests, logged in
`review/tests-first-check.log` (EXIT 1). The new tests need these members, which ffxu-dev doesn't have:

| File | Missing members |
|---|---|
| ModelDetailTests | `OutfitYunaWedding`, `IsCanonicalSwapModel`, `AnyOutfitSwapActive`, `YunaOutfitLabels/IndexOf/ForIndex/ChoiceAvailable/Note` |
| OptionsButtonRowTests | `PcMenuChoiceRow.ChoiceAvailable` |

So every core new test fails before the lane's change: it can't compile without the change. I then restored the lane's
files, and the tree is clean.

## Fixes

None. Nothing I found needed a code change.

## Checks

- `tools/unity.sh check` on c79a4766d: compile OK, EXIT 0 (`review/check1.log`).
- `tools/unity.sh test EditMode "ModelDetail|Outfit|X2|Retarget|Cloth|Drape|PartyPicker|Portrait|OptionsPanel|PcSettings|OptionsButtonRow|SettingsChoiceGroups|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`:
  479 total / 470 passed / 0 failed / 9 skipped.
- Tests fail first: shown (see above).
- Live: player built on c79a4766d and synced to x-boss with
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/yuna-wedding-outfit-review`; developer save 105 only; one run at a time under
  `nice -n 15`.
  - `rem-wed-battle` (`--md-victory`): PASS, victory pose with c121.
  - `rem-wed-attack` (360-frame clip): PASS, 0 skipped.
  - `cla-wed-attack` (360-frame clip): PASS, 0 skipped, c043.
  - `cla-wed-field` and `rem-wed-field` (`--md-walk`): PASS.
  - Every run: log-scan 0 exception/error lines.
- Sweep: not run. No drawing code changed in this review.

## Follow-ups

1. **Authored cloth surfaces.** Cloth on the dress is gravity drape only: 0 of 2 authored cloth surfaces matched on
   c121, 0 of 5 on c043. It looks right in the run, but a proper chain map for the back panel would let it react to
   turns. This belongs with B438 costume-cloth.
2. **c043 has no eyelids.** The Classic dress does not blink. This is the model's own limit.
3. **Field clips show Tidus, not Yuna.** `--md-walk` drives only the leader, so Yuna never walks in the dress in a
   field clip. A self-test option to walk a chosen party member, or to put Yuna in the lead, would make a field-walk
   drape check possible. Battle covers running for now.
4. **sizeRatio for canonical-rig swaps.** The ratio is not comparable for canonical-rig swaps (x2_*, c121, c043). It
   could use the shared bones only, or skip these swaps.
5. The leak test showed +10 meshes once, `--md-low-hp` is fragile, and the kami01 wide shot is small. These come from
   the lane's report and are still open.

## Stills for the lead

All are in `.scratch/yuna-wedding-outfit/review/stills/`:
- `rem-wed-run-crop.png` and `cla-wed-run-crop.png`: Yuna's attack run (the drape in motion), Remastered and Classic.
- `rem-wed-attack.mp4` and `cla-wed-attack.mp4`: the full 60 fps clips.
- `rem-victory-body.png` and `cla-battle-body.png`: the dress, the staff grip and the scale, in each look.
- `fields-sheet.png`: field body Remastered and Classic, the right-hand close-up, and the Classic battle body.
