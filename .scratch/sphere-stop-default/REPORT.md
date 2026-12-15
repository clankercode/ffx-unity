ready 20345e32f

## What changed

- `UserSettings.cs`: `SphereGridStopBeforeSkip` now defaults to `true`; new field
  `SphereGridStopBeforeSkipVersion = 1` with the one-time migration in `UserSettings.Load`
  (mirrors `UnderwaterVersion`): version is reset to 0 before `FromJsonOverwrite`, and a file
  from before the change (no version field, so holding the old Off default) gets On once and
  the version stamp; a file saved at version 1 keeps the player's Off. The command-line
  override `--sphere-grid-stop-before-skip=on|off` is untouched.
- `SphereGridView.cs`: toggle label "Stop before a skipped node (missing sphere)".
- Comment updates: the setting's comment in `UserSettings.cs`, the self-test comment in
  `SphereGridSelfTest.cs` (stage 4), and `docs/dev-tools.md` (`--selftest-sphere-grid=mouse`
  line, which now also notes the on-by-default).

## Label chosen

"Stop before a skipped node (missing sphere)" (the brief's primary label). Not visually
verified at UI scale 2 — the brief says no live run is needed for text/default-only changes;
the fallback "Stop at a node short of spheres" was not used. The lead may want a one-picture
owner check.

## Tests written first (red), then made green

- `SphereGridViewTests.StopBeforeSkippedNodeCheckboxExistsAndHaltsSweepBeforeFirstSkippedNode`:
  label text now asserted exactly; default-ON preview (1 light, halt at node 1), then OFF
  (2 lights past the skip), then ON again (halt + persists to UserSettings).
- `SphereGridUpgradeTests.UserSettingsStopBeforeSkipDefaultsOnSavesLoadsAndRespectsCliOverride`
  (renamed from `...SavesLoadsAndRespectsCliOverride`): fresh settings on, version 1; Off saved
  at version 1 stays Off after reload; CLI on/off overrides unchanged.
- `SphereGridUpgradeTests.OldSettingsFileStopBeforeSkipDefaultsOnOnceAndOffPicksStay` (new):
  old JSON without the version and holding false migrates to true (version 1); JSON at
  version 1 with false stays false.

Red evidence: first `tools/unity.sh test EditMode "SphereGrid|UserSettings|PcSettings"` run
(`.scratch/sphere-stop-default-red.log`, exit 6) failed at compile with CS1061
`'UserSettings' does not contain a definition for 'SphereGridStopBeforeSkipVersion'` (x4) —
the new tests could not pass against the unmodified source.

## Checks (from the worktree, after the fix)

- `tools/unity.sh check` → exit 0, "FFXU compile ok" (queued ~6 min for a build slot; log
  `.scratch/sphere-stop-default-check.log`).
- `tools/unity.sh test EditMode "SphereGrid|UserSettings|PcSettings"` → exit 0; result XML
  `.scratch/unity-EditMode.xPPD3uyn.xml`: **total 119, passed 119, failed 0, skipped 0**
  (log `.scratch/sphere-stop-default-green.log`).

## Commit

`20345e32f` on `lane/sphere-stop-default`; privacy check clean; only the six lane files
committed (no Unity re-saved assets or Packages diffs appeared in this worktree).

## Left in .scratch

`.scratch/sphere-stop-default/` (this report), the red/green/check logs and the final-exits
marker, plus the two unity-EditMode result XMLs the runs named (the cited evidence).
