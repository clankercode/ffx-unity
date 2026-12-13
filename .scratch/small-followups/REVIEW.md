land with follow-ups
reviewed head 9cf8d0642 (lane); review fix c34cde063

# B285 small-followups: review (Opus, medium)

## Findings

1. **Picker HP colours: right.** `PartyPickerView.Card.Bind` calls `PartyBars.ClassifyHp(hp, max, ko)`, which hands
   off to `BattleHudView.ClassifyHp` (B94's `LowHpThreshold` / `CriticalHpThreshold`). The picker copies no
   thresholds. Boundaries checked by reading the code and through the test, all on the picker's own `Card.Bind`
   path:
   - 0/0 → Normal (PartyBars' empty-slot rule);
   - 0/100 → KO;
   - 24% and 25% → Critical;
   - 26% and 49% → Low;
   - 50% and full → Normal;
   - the KO flag wins at full, Low and Critical HP;
   - 499, 500, 249 and 250 out of 999 land in the right tiers.

   Both the bar and the HP number get each class. Both looks style all three classes with B94's colours (`#ffb044`,
   `#ff9052` and `#ff9d8a`, the same as `ffxu-battle.uss` and `ffxu.uss`). The fill now goes through
   `PartyBars.ApplyFill`, so a 0 fill is hidden instead of leaving a 0% stub. I looked at both pictures myself: at
   SLv 3, Lulu (154/380, 40%) is orange and Tidus (94/520, 18%) is red-orange, number and bar. Yuna (54%) and Wakka
   (full) are green/white, in Remastered and in Classic.
2. **Command-line rows: right.** `Choice(... commandLine: true)` sets `Row.CommandLine` and adds `pc-binding-fixed`.
   `Refresh` keeps it (`!en || row.CommandLine`). The three removed per-row adds (Pause while minimized, Frame limit
   when unfocused, Sensor) each pass `commandLine:` with the same condition they used to add the class under, so no
   row lost its grey. Every other `commandLine:` caller now greys too. That is the fix the brief asked for, and it
   covers Resolution, Window mode, Monitor, In the background, UI layout, Look, AO, AA, Smooth hands, High-detail,
   Apply to, Skip FMV, 60 fps movies, AP share, Message skip, 3D spoils, Show room number, Vanilla sphere grid bg,
   Subtitle background, Autosave indicator and Lua mods. Rows that don't pass `commandLine` only grey through
   `enabled`/`enabledWhen`, as before (the test checks Save anywhere). Pinned rows still refuse writes: each change
   lambda returns early. The AP share tests and the new test step a pinned row and check that the saved value doesn't
   change. The Settings › Game picture shows `AP share (command line) ‹ On ›` greyed above an unpinned Sensor.
3. **Gap found and fixed (c34cde063).** The lane's tests didn't cover `Refresh`. Dropping `|| row.CommandLine` there
   still passed 61/61. Under that mutation, a pinned row that also has `enabledWhen` (Smooth hands, AA, AO, 60 fps
   movies) would lose its grey after a Classic → Remastered switch. New test
   `ApShareTests.PinnedRowStaysGreyedWhenRefreshReenablesIt`: `--smooth-hands` pinned, Classic → Remastered,
   `Show()` re-reads the pages. It checks that unpinned Water loses its grey, pinned Smooth hands stays greyed but
   enabled, and a step leaves the saved value alone. It fails with the mutation (3/4) and passes without it (4/4).
4. **README: right.** `nm -D --defined-only .../libffx_unity_core.so | awk '$3 ~ /^ffxu_/' | wc -l` gives 253 on this
   worktree's installed library. It is a "how to count" line in place of a number that goes stale.

## Mutations (run by me)

- `ApplyHpState`: `low = false` → `CardHpBarUsesB94ColoursAcrossAllBoundariesAndBothLooks` fails (60/61).
- `Refresh`: drop `|| row.CommandLine` → with the lane's tests 61/61 pass (the gap). With the new test,
  `PinnedRowStaysGreyedWhenRefreshReenablesIt` fails (3/4).
- Both reverted; the tree is clean.

## Checks

- `tools/unity.sh check`: `FFXU compile ok` (lane head).
- `tools/unity.sh test EditMode "PartyPicker|HpColour|BattleHud|OptionsPanel|ApShare|Sensor"`: 61/61 on the lane
  head, 62/62 with the review test.
- No player runs: the fix is test-only, so nothing draws differently. The lane's sweep (3/3 exact) and pictures still
  hold.
- `ffxu-dev` is unchanged at 58f4dc245 (already merged at 9cf8d0642).
- Privacy check clean.

## Follow-ups (nits, none blocking)

- Outside the brief, the lane added `.picker-classic .picker-bar { border-radius: 0; background-color:
  rgba(4,6,18,.9) }`: square, darker bar tracks in Classic. It looks right in the Classic picture. The owner check
  below mentions it.
- The `.picker-classic .picker-hp*.picker-hp-*` rules repeat the base rules with the same colours. Right now they only
  document "both looks"; they are only needed if Classic ever gets its own palette.
- `PickerRow.Ko` is derived from HP == 0, and `Card.Bind` derives it again. If the game's KO status bit ever reaches
  the model, the field is the place to feed it.
- Controls-page binding rows (`BindingRow`) don't go through `Choice` and have no command-line pin, so the rule doesn't
  apply to them. Note this if a future pin is added there.

## Owner check

- Triangle › Status (or Items › Use), with one member under 50% HP and one at or under 25%, in Remastered and in
  Classic (F7): the under-50% member's HP number and bar are orange, the ≤25% member's are a deeper red-orange,
  members at 50% or more stay green/white, and a KO'd member is salmon. In Classic the bar tracks are now square and
  darker.
- Launch with `--ap-share=on` (or `--smooth-hands=on`) and open Esc › Settings: the pinned row reads
  `(command line)`, is greyed like Sensor under `--always-sensor`, and doesn't change your saved setting. With
  `--smooth-hands=on`, press F7 to Classic and back: the row stays greyed.
