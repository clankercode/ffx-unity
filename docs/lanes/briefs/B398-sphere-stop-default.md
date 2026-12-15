# B398 sphere-stop-default: "Stop before a skipped node" on by default, with a short reason in its label

Owner request 2026-12-15 (in chat): "'Stop before a skipped node' should be checked by default and append ' (when
missing required sphere)' or something like that (i'm sure there are better words to pick that are more concise)".

## What is known

- B388 sphere-grid-mouse (9f33a6579) added the checkbox under Move & Sweep in the Sphere Grid inspector:
  `Runtime/UI/SphereGridView.cs` ~l.594 (`_stopBeforeSkipToggle`, text "Stop before a skipped node"), setting
  `UserSettings.SphereGridStopBeforeSkip` (`Runtime/UserSettings.cs` ~l.322, default false, command line
  `--sphere-grid-stop-before-skip=on|off`, read ~l.507).
- The label is also named in `Tests/EditMode/SphereGridViewTests.cs` (~l.1007), `SphereGridSelfTest.cs` (~l.1091),
  `docs/dev-tools.md` and `docs/lanes/OWNER-CHECKS.md` (check 348).
- Default changes for existing players use a one-time versioned migration in `UserSettings.Load` (see
  `UnderwaterVersion`, `SubtitleScaleVersion` ~l.365-400): a file from before the change that still holds the old
  default gets the new one once; later picks stay.

## Do

1. Default `SphereGridStopBeforeSkip = true`. Add `SphereGridStopBeforeSkipVersion` and the one-time migration
   (old files holding false get true once; the field is set to the current version on new files too, like the
   others). The command-line override keeps working.
2. Label: "Stop before a skipped node (missing sphere)". Keep it one line in the inspector at UI scale 1 and 2;
   if it wraps or clips, use "Stop at a node short of spheres" instead and say which you chose.
3. Update the test, self-test comment, `docs/dev-tools.md` and the comment on the setting. Don't edit
   OWNER-CHECKS.md (the lead does).
4. Tests that fail first: a fresh settings object has it on; an old file without the version and with false is
   migrated to true; a file at the new version with false stays false; the toggle label text.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "SphereGrid|UserSettings|PcSettings"`.
- No live run needed (text and default only); no sweep.
