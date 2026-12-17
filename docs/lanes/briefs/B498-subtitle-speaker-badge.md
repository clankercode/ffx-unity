# B498 subtitle-speaker-badge: "Subtitle speaker" defaults to Badge

Owner request (2026-12-17, in chat): "\"Subtitle speaker\" setting default should be \"Badge\"."

## What is known

- `UserSettings.SubtitleNameStyle` (Runtime/UserSettings.cs ~362, an int: 0 Tinted, 1 Badge, 2 Gold, 3 Legacy) has
  no initializer, so the default is 0 = Tinted. The comment says "Tinted (default)".
- `MessageView.SubtitleNameStyles` / `SubtitleNameStyle(int)` (Runtime/UI/MessageView*.cs ~1788) map out-of-range
  values to 0; `ParseSubtitleNameStyle` reads the run-only `--subtitle-name-style=` argument.
- Settings › Interface row: Runtime/UI/OptionsPanel.cs ~649 (description text names the styles).
- One-time default migrations live in `UserSettings.Load` (~405-440): `SubtitleScaleVersion`, `MovieFrameGenVersion`
  etc. JsonUtility writes every field, so every saved settings.json holds 0 (Tinted) whether or not the player chose it.

## Do

1. Default to Badge for new settings (field initializer 1, or a named constant used everywhere a default is meant,
   including the out-of-range fallback in `MessageView.SubtitleNameStyle`).
2. Existing settings files: add `SubtitleNameStyleVersion` like `SubtitleScaleVersion` (set to 0 before
   `FromJsonOverwrite`, version 1 after): a file from before it that holds 0 (the old default) gets Badge once; any
   other value stays. After that a player who picks Tinted keeps Tinted.
3. Fix the comments and any doc that says Tinted is the default (grep "Tinted").
4. Tests that fail first (EditMode): new settings → Badge; old file with 0 and no version → Badge; old file with 2
   (Gold) → Gold; file with version 1 and 0 → Tinted stays; out-of-range → Badge.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "UserSettings|GameUi|SettingsChoiceGroups|MessageView|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`
  (+ any class you touch), and `python3 -I tools/check-test-filter.py` on that filter. No live run needed.
