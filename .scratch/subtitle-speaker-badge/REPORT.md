ready a7279401f

# B498 subtitle-speaker-badge: report

## What changed

- `Runtime/UI/MessageView.cs`: new `SubtitleNameStyleDefault = 1` (Badge); `SubtitleNameStyle(int)`
  now falls back to it for out-of-range values instead of 0.
- `Runtime/UserSettings.cs`: `SubtitleNameStyle` defaults to `MessageView.SubtitleNameStyleDefault`
  (Badge); new `SubtitleNameStyleVersion = 1`. In `Load`, a file without version 1 that still holds 0
  (Tinted, the old default every saved file had) gets Badge once; any other value stays, and a Tinted
  pick made after the move stays (the saved file then says version 1). Comment updated.
- New `Tests/EditMode/SubtitleNameStyleTests.cs` (5 tests): fresh settings are Badge; old file with 0
  and no version moves to Badge once and saves version 1; a later Tinted pick survives save/load;
  Gold/Legacy stay and a file with no field gets Badge; out-of-range maps to Badge; fresh Settings
  row shows "Badge". `.meta` included.
- Docs: a grep for "Tinted" found no doc claiming Tinted was the default (only the C# comment, fixed).
  No Lua API involved: this is a C# settings default only.

## Commands and results

- Red (before code, tests added): `tools/unity.sh check` -> `error CS1061` for
  `SubtitleNameStyleVersion`, `EXIT=1`.
- `tools/unity.sh check` -> `FFXU compile ok`.
- `tools/unity.sh test EditMode "UserSettings|GameUi|SettingsChoiceGroups|MessageView|SubtitleNameStyle|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`
  -> 215 total, 215 passed, 0 failed, 0 skipped (all 5 new tests passed). Filter had
  `SubtitleNameStyle` added so the new class is selected.
- `python3 -I tools/check-test-filter.py "<same filter>"` -> ok, selects `FFXU.Tests.SubtitleNameStyleTests`.
- `python3 -I tools/check-privacy.py` -> `privacy: clean`.
- Merged `ffxu-dev` cleanly (merge commit `a7279401f`; code commit `37d4503f7`). On the merged tree:
  `tools/unity.sh check` -> `FFXU compile ok`; same filter rerun -> 215 total, 215 passed, 0 failed,
  0 skipped (`result="Passed"`).
- One post-merge run before the clean rerun had all 215 test cases passed but the `RealDataIsolation`
  TearDown inconclusive: a foreign live player (PID 3252872, not mine) wrote a mod log under the real
  data folder mid-run; the rerun was clean. The wedged `unity test` CLI wrapper from that run was
  stopped by exact PID. No live player run was needed (brief).
- Run folders cleaned on both boxes (`xleft.sh clean --all` -> nothing there). Left in `.scratch/`:
  this report and logs (`check*.log`, `test*.log`, `green.log`, `postmerge*.log`).

## Follow-ups

- None required. Out-of-range saved values stay in the file; the view and Settings row show Badge.
