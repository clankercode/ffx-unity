land with follow-ups
reviewed head 58f4dc245 (lane 0be0a0ce2 + merge of ffxu-dev 631558589, docs only)

# B282 subtitle-scale: independent review (Opus, medium)

## Findings

1. **What counts as a subtitle: right.** `MessageView.IsSubtitleWindow` = `IsBare` (known frame, kind 1/2,
   no option rows) minus pitched blitzball logs, minus corner-anchored blitzball names, minus route-map borderless
   labels unless a movie plays. Checked against the update path (`MessageView.cs` ~1645): it is set for every
   game window each update and for the test line (window 15). Covered: cutscene/field window 0, battle
   `win=0 kind=1` (bare since B184), movie subtitles (bare windows, borderless exception while `MovieView` is
   active), speaker label and band (both are children of the same `Window`). Not covered (correct): plated kinds
   0 and 3-11, any window with choice rows, blitzball names and logs, route-map labels, every non-MessageView UI
   (menus, HUD, battle panels, tutorials with a plate, bug report). Plateless field prompts (examine prompts,
   kind 1/2 with no rows) do scale: they are the same bare lines the brief lists, fine.
   `BugReports.cs` changed only to add "subtitle size N%" to the report's settings line: harmless and useful.
2. **One rule in one place: yes.** `SubtitleScale.MultiplierForPanel` is the single helper (panel × setting,
   clamped to `MaxCombined` by safe height and 24 em across, floored at 8 physical px); `MessageView` calls it
   through one `SubtitleScaleNow()`; no other copies. 100% returns exactly 1.0 before any clamp, and
   `Window.SyncSubtitleScale` then clears every inline style it ever set back to `StyleKeyword.Null` (body, fill,
   outline, speaker size/padding/border) and restores band/More to the constructor's own inline values, so a
   window scaled and then returned to 100%, or turned into a non-subtitle (`Subtitle=false` → want 1), or reused
   after `HideNow`, draws as before the lane. No per-frame restyle: `Tick` compares the (mult, px) pair and the
   Skip FMV visibility bool and only acts on change; the per-window check is float math, no allocation (lane test
   `SteadyFramesWithScaledSubtitlesAllocateZeroBytes`).
3. **Layout: holds in the pictures.** I looked at `contact-sheet.png` and crops of the battle/movie/field rows
   myself. 200% grows upward (battle: bottom edge kept from the TO rect, `FrameY1 * view.y/416`); at Interface
   162% × 200% the battle line is clamped and stays left of `#battle-party` (`ClearObstacle` still runs after the
   growth); movie lines start right of Skip FMV at every size (`ClearLeftObstacle`, field/movie only); band grows
   with the line (outsets scale, never below the feather). 50% at Interface 100% is small (8 px floor) but
   whole-pixel and legible. 21:9 Classic rows the same.
4. **The setting: right.** Default 1.0, clamped 50-200% on load, saved by `Persist`; Left/Right/pad/wheel step
   21 stops (5% below 100, 10% above), Confirm and the Reset button go to 100%; `--subtitle-scale=N` is read in
   `WithOverrides` (run copy only, never saved) and `SubtitleScale.CliPinned` greys and locks the row
   (`_write` refuses when pinned). The row also shows "(fits at N%)" when the clamp bites.
5. **Tests: real.** `SubtitleScaleTests` 20 cases cover 100% exactness, the multiply, the clamp, the CLI override,
   the subtitle rule, the live MessageView path, Skip FMV clearance and steady-state allocation. Lane's 6
   mutations are in `mutations.txt`; my own mutation (drop the route-map-label exclusion from
   `IsSubtitleWindow`) failed `SubtitleWindowRuleMatchesOnlySubtitlesAndExcludesBoxesAnd2DAlignedLabels` (19/20),
   reverted.

## Fixes

None needed. Only commit: merge of `ffxu-dev` (631558589, a brief) into the lane.

## Checks (mine, this head)

- `tools/unity.sh check`: FFXU compile ok.
- `tools/unity.sh test EditMode "MessageView|MessagePages|Subtitle|OptionsPanel|UserSettings|InterfaceScale"`:
  99/99 passed.
- Mutation run (`SubtitleScale` filter): 19/20, the expected test failed; source restored.
- Player `FFXU_UNITY_SOURCE=head tools/unity.sh build linux64` succeeded; `xleft.sh sync` (17127d533 player) then
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/subtitle-scale-review tools/xleft.sh sweep 7 15 27`: 3/3 PASS, 3 exact
  map/update matches, means 9.18 / 6.889 / 6.681. Both boxes cleaned (`clean --all`).
- Cost: not re-measured (medium review); the code path only does float compares per frame when nothing changes,
  and the lane's x-left numbers show main/render/GPU flat across 50/100/200%.

## Follow-ups

1. **Merge with B280 `ui-scale-2`**: `git merge-tree` of this head with `lane/ui-scale-2` (6f7d467a8) gives two
   small textual conflicts, both "keep both sides":
   - `OptionsPanel.cs` Interface-scale row callback: keep B280's new body and add `_subtitleScale?.Refresh();`
     after `_ui.SetScale(...)`; Confirm dispatch: B280's `Confirm(row)` must still reset the Subtitle size row
     (route `row.SubtitleScale != null` to `Change(row, 0)` or give that row a `Confirm` like B280's Scale row).
   - `UserSettings.Clamp`: keep B280's `UiScale` line and B282's `SubtitleScale` line.
   Every `InterfaceScale` member B282 uses (`Base`, `Clamp`, `Current`, `Panel(...)`, `Percent`) still exists in
   B280. B280 makes `Panel` = `Base × Shown(setting)` and shrinks the message box share below 100%; B282 only
   multiplies on the resulting panel scale, so the rule holds, but the lane that lands second should rerun the
   `Subtitle|InterfaceScale` tests and look at one 200% battle picture.
2. Prompts (plateless kind 1/2 field prompts with no rows) scale with subtitles. Matches the brief's wording; worth
   one owner look in case they want only spoken lines.

## Owner check

Open Settings › Interface › Subtitle size during a cutscene, a battle line and a movie with subtitles: step it
50%-200% with Left/Right, the wheel or the pad, and Reset (or Enter) back to 100%. Subtitles, speaker names and
the subtitle band should resize at once, grow upward from the bottom, and stay clear of the party panel and the
Skip FMV button; menus, boxed dialogue, choices and the HUD stay the same size. At a large Interface scale the
row shows "(fits at N%)" when it can't grow further. Start with `--subtitle-scale=150` to see the row greyed and
your saved choice left untouched.
