# B406 settings-descriptions: a short description line under every Settings row

Owner request 2026-12-15 (in chat, with the fog-of-war request): every settings row should be able to say what it
does. B397 fog-reveal added the slot: an optional `description:` argument on `Choice`, `ChoiceRow`, `Audio`,
`ScaleRow` and `SubtitleScaleRow` in `unity/FFXUnity/Assets/FFXU/Runtime/UI/OptionsPanel.cs` (`AttachDescription`,
USS `.pc-setting-desc` in `pc-menu.uss`; blank text takes no space). Only "Minimap: fog of war" has one today.

## Do

1. Write one description for every Settings row on every page (Graphics, Interface, Audio, Gameplay, Controls
   header rows, Mods page rows if they use the same helpers). Each is one plain sentence, at most ~100 characters,
   saying what the setting changes and, where it matters, its cost or when it applies ("Only in Remastered", "Takes
   effect after a restart"). No marketing words. Read the code each row drives so the sentence is true: say what
   it really does, not what its name suggests. If a row's effect is unclear from the code, write the narrowest true
   sentence and list the row in the REPORT.
2. Rows whose label already says it all (e.g. "Music volume") still get a line only if it adds something; leaving
   one blank is fine, but list every blank row in the REPORT with why.
3. Text is FFXU's own words (not game text). Keep labels as they are.
4. Tests that fail first: every row on every page either has a non-blank description or is on an explicit,
   commented allow-list in the test; no description over 120 characters; no description equals its row's label.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode
  "PcMenu|Options|SettingsChoiceGroups|UserSettings|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- No player pictures needed (text only); the lead or reviewer looks at one Settings page in a build.

## Not this lane

- Layout changes to the Settings pages beyond the existing slot.
